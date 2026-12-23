using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Microsoft.Extensions.Options;
using Pgvector;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using System.Text.RegularExpressions;

namespace SkladApi.Controllers;

[ApiController]
[Route("api/nomenclature")]
[Authorize(Roles = AppRoles.AdminOrStorekeeper)]
public class NomenclatureController : ControllerBase
{
    // Ограничения "Номенклатура": длинные значения отклоняются PostgreSQL (22001).
    private const int МаксимальнаяДлинаКода = 20;
    private const int МаксимальнаяДлинаНазвания = 200;
    private const int МаксимальнаяДлинаАртикула = 50;
    private const int МаксимальнаяДлинаКраткогоНазвания = 50;
    private const int МаксимальнаяДлинаСтраны = 50;
    private const int МаксимальнаяДлинаОписания = 1000;
    private const int МаксимальнаяДлинаЗначенияХарактеристики = 500;

    // Верхняя граница батча: одна накладная крупнее вряд ли будет, а Ollama
    // получает один HTTP-запрос на весь список.
    private const int МаксимумПозицийВBatch = 100;

    private readonly IНоменклатураRepository _номенклатура;
    private readonly IEmbeddingService _embeddings;
    private readonly ILogger<NomenclatureController> _logger;
    private readonly MediaStorage? _media;

    public NomenclatureController(
        IНоменклатураRepository номенклатура,
        IEmbeddingService embeddings,
        ILogger<NomenclatureController> logger,
        MediaStorage? media = null)
    {
        _номенклатура = номенклатура;
        _embeddings = embeddings;
        _logger = logger;
        _media = media;
    }

    /// <summary>Активная номенклатура; поиск по названию или артикулу.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<НоменклатураDto>>> Get(
        [FromQuery] string? q,
        [FromQuery] bool onlyWebshop = false,
        [FromQuery] int limit = 50)
    {
        var products = await _номенклатура.GetActiveAsync();

        if (!string.IsNullOrWhiteSpace(q))
        {
            products = products
                .Where(product =>
                    product.Название.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    (product.Артикул?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                .ToList();
        }

        if (onlyWebshop)
        {
            products = products.Where(product => product.ПоказыватьВМагазине).ToList();
        }

        return Ok(products.Take(Math.Clamp(limit, 1, 200)).ToList());
    }

    /// <summary>Семантический поиск по названию: косинус между векторами.</summary>
    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string? q,
        [FromQuery] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return BadRequest(new { error = "Поисковый запрос пуст." });
        }

        // Векторный поиск выключен — прозрачно отдаём лексический результат.
        if (!_embeddings.IsAvailable)
        {
            return Ok(await LexicalSearchAsync(q.Trim(), limit));
        }

        float[] query;

        try
        {
            query = await _embeddings.GetEmbeddingAsync(q.Trim(), cancellationToken);
        }
        catch (Exception exception)
            when (!cancellationToken.IsCancellationRequested
                && exception is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(
                exception, "Эмбеддинг недоступен — лексический fallback в search");

            return Ok(await LexicalSearchAsync(q.Trim(), limit));
        }

        var rows = await _номенклатура.SearchByVectorAsync(
            new Vector(query), Math.Clamp(limit, 1, 50));

        var scored = rows
            .Select(row => new
            {
                row.Id,
                name = row.Название,
                score = Math.Round(row.Cosine ?? 0, 4),
            })
            .ToList();

        return Ok(scored);
    }

    /// <summary>
    /// Кандидаты для ручного выбора позиции: гибрид косинуса и Левенштейна,
    /// кандидаты с несовпадающими размерами отбрасываются.
    /// </summary>
    [HttpGet("candidates")]
    public async Task<IActionResult> Candidates(
        [FromQuery] string? q,
        [FromQuery] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return BadRequest(new { error = "Поисковый запрос пуст." });
        }

        var text = q.Trim();

        if (!_embeddings.IsAvailable)
        {
            return Ok(await LexicalCandidatesAsync(text, limit));
        }

        float[] query;

        try
        {
            query = await _embeddings.GetEmbeddingAsync(text, cancellationToken);
        }
        catch (Exception exception)
            when (!cancellationToken.IsCancellationRequested
                && exception is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(
                exception, "Эмбеддинг недоступен — лексический fallback в candidates");

            return Ok(await LexicalCandidatesAsync(text, limit));
        }

        var rows = await _номенклатура.SearchByVectorAsync(
            new Vector(query), CandidatePool(limit));

        var scored = ScoreCandidates(text, rows, limit);

        return scored.Count == 0
            ? Ok(await LexicalCandidatesAsync(text, limit))
            : Ok(scored);
    }

    /// <summary>
    /// Кандидаты для нескольких позиций сразу: один вызов эмбеддингов на весь батч
    /// и одно чтение таблицы векторов. Для накладной из 20 строк это 1 запрос
    /// к Ollama вместо 20.
    /// </summary>
    [HttpPost("candidates/batch")]
    public async Task<IActionResult> CandidatesBatch(
        [FromBody] CandidatesBatchRequest? request,
        CancellationToken cancellationToken = default)
    {
        var queries = (request?.Queries ?? [])
            .Select(query => query?.Trim() ?? string.Empty)
            .Where(query => query.Length > 0)
            .ToList();

        if (queries.Count == 0)
        {
            return BadRequest(new { error = "Список позиций пуст." });
        }

        if (queries.Count > МаксимумПозицийВBatch)
        {
            return BadRequest(
                new { error = $"Слишком много позиций: не больше {МаксимумПозицийВBatch}." });
        }

        var limit = Math.Clamp(request?.Limit ?? 5, 1, 20);

        if (!_embeddings.IsAvailable)
        {
            return Ok(await LexicalBatchAsync(queries, limit));
        }

        float[][] vectors;

        try
        {
            vectors = await _embeddings.GetEmbeddingsAsync(queries, cancellationToken);
        }
        catch (Exception exception)
            when (!cancellationToken.IsCancellationRequested
                && exception is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(
                exception, "Эмбеддинг недоступен — лексический fallback в candidates/batch");

            return Ok(await LexicalBatchAsync(queries, limit));
        }

        var results = new List<CandidatesBatchItem>(queries.Count);

        for (var index = 0; index < queries.Count; index++)
        {
            var rows = await _номенклатура.SearchByVectorAsync(
                new Vector(vectors[index]), CandidatePool(limit));
            var scored = ScoreCandidates(queries[index], rows, limit);

            results.Add(new CandidatesBatchItem(
                queries[index],
                scored.Count > 0
                    ? scored
                    : await LexicalCandidatesAsync(queries[index], limit)));
        }

        return Ok(results);
    }

    /// <summary>
    /// Пересобирает векторы номенклатуры: проверяет колонку "Вектор" (vector(1024))
    /// и считает эмбеддинги для строк, где вектор пуст или неверной длины.
    /// </summary>
    [HttpPost("embeddings/rebuild")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> RebuildEmbeddings(
        [FromQuery] int batch = 16,
        CancellationToken cancellationToken = default)
    {
        if (!_embeddings.IsAvailable)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = DisabledAiMessages.Embeddings });
        }

        await _номенклатура.EnsureVectorColumnAsync();

        var pending = await _номенклатура.GetWithoutVectorAsync();
        var updated = 0;
        var failed = 0;

        foreach (var chunk in pending.Chunk(Math.Clamp(batch, 1, 64)))
        {
            try
            {
                var vectors = await _embeddings.GetEmbeddingsAsync(
                    chunk.Select(item => item.Название).ToList(), cancellationToken);

                for (var index = 0; index < chunk.Length; index++)
                {
                    await _номенклатура.UpdateVectorAsync(chunk[index].Id, new Vector(vectors[index]));
                    updated++;
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Не удалось посчитать эмбеддинги для пачки");
                failed += chunk.Length;
            }
        }

        return Ok(new { pending = pending.Count, updated, failed, dimensions = _embeddings.Dimensions });
    }

    /// <summary>Состояние сервиса эмбеддингов: узел, размерность, покрытие векторами.</summary>
    [HttpGet("embeddings/status")]
    public async Task<ActionResult<EmbeddingsStatusDto>> EmbeddingsStatus(
        [FromServices] IEmbeddingsHealthProbe embeddingsProbe,
        [FromServices] IOptionsMonitor<EmbeddingSettings> embeddingSettings,
        CancellationToken cancellationToken)
    {
        var settings = embeddingSettings.CurrentValue;
        var available = await embeddingsProbe.IsAliveAsync(cancellationToken);
        var (total, withVector) = await _номенклатура.GetVectorStatsAsync();

        return Ok(new EmbeddingsStatusDto(
            settings.Enabled,
            settings.BaseUrl,
            settings.Model,
            settings.Dimensions,
            available,
            total,
            withVector,
            total - withVector));
    }

    /// <summary>
    /// Быстрый поиск для ввода с клавиатуры: точный LIKE по Код/Артикул/Название,
    /// без эмбеддингов и без обращения к Ollama.
    /// </summary>
    [HttpGet("quick-search")]
    public async Task<ActionResult<IReadOnlyList<НоменклатураQuickDto>>> QuickSearch(
        [FromQuery] string? q,
        [FromQuery] int limit = 15)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Ok(Array.Empty<НоменклатураQuickDto>());
        }

        var rows = await _номенклатура.QuickSearchAsync(q, limit);

        return Ok(rows);
    }

    /// <summary>Следующий свободный код для быстрого создания позиции.</summary>
    [HttpGet("next-code")]
    public async Task<IActionResult> NextCode()
    {
        try
        {
            return Ok(new { код = await _номенклатура.GetNextCodeAsync() });
        }
        catch (PostgresException exception)
        {
            _logger.LogError(exception, "Не удалось вычислить следующий код номенклатуры");

            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "Справочник номенклатуры недоступен: проверьте PostgreSQL." });
        }
    }

    /// <summary>
    /// Последняя закупочная цена: приоритет — текущий поставщик, затем любой,
    /// затем цена из карточки. Для подстановки в строку прихода.
    /// </summary>
    [HttpGet("{id:int}/last-price")]
    public async Task<ActionResult<LastPurchasePriceDto>> LastPrice(
        int id,
        [FromQuery] int? supplierId,
        [FromServices] IPurchasePriceRepository purchasePrices,
        CancellationToken cancellationToken)
    {
        var price = await purchasePrices.GetLastAsync(id, supplierId, cancellationToken);

        return price is null
            ? NotFound(new { error = "Номенклатура не найдена." })
            : Ok(price);
    }

    /// <summary>Справочники для быстрого создания номенклатуры «на лету».</summary>
    [HttpGet("references")]
    public async Task<ActionResult<НоменклатураReferencesDto>> References()
    {
        return Ok(await _номенклатура.GetReferencesAsync());
    }

    /// <summary>Карточка товара для админки: фильтры по типу/группе/виду + поиск.</summary>
    [HttpGet("admin")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<ActionResult<IReadOnlyList<НоменклатураАдминDto>>> Admin(
        [FromQuery] string? q,
        [FromQuery] int? типId,
        [FromQuery] int? группаId,
        [FromQuery] int? видId,
        [FromQuery] int? единицаId,
        [FromQuery] DateTime? датаС,
        [FromQuery] DateTime? датаПо,
        [FromQuery] string? статусВитрины,
        [FromQuery] int limit = 100)
    {
        var rows = await _номенклатура.SearchAdminAsync(
            q, типId, группаId, видId, единицаId, датаС, датаПо, limit, статусВитрины);

        return Ok(rows);
    }

    /// <summary>Полная карточка номенклатуры для админки.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<НоменклатураКарточкаDto>> Card(
        int id,
        CancellationToken cancellationToken)
    {
        var card = await _номенклатура.GetCardAsync(id);

        if (card is null)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        if (_media is not null && !string.IsNullOrWhiteSpace(card.ФотоОтносительныйПуть))
        {
            card.ФотоУрл = _media.GetPublicUrl(card.ФотоОтносительныйПуть);
        }

        return Ok(card);
    }

    /// <summary>Полное сохранение карточки и характеристик (PUT).</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> UpdateCard(
        int id,
        [FromBody] ОбновитьНоменклатуруКарточкуDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        if (string.IsNullOrWhiteSpace(request.Название))
        {
            return BadRequest(new { error = "Название обязательно." });
        }

        if (request.Название.Trim().Length > МаксимальнаяДлинаНазвания)
        {
            return BadRequest(
                new { error = $"Название длиннее {МаксимальнаяДлинаНазвания} символов." });
        }

        if (request.Артикул?.Trim().Length > МаксимальнаяДлинаАртикула)
        {
            return BadRequest(
                new { error = $"Артикул длиннее {МаксимальнаяДлинаАртикула} символов." });
        }

        if (request.КраткоеНазвание?.Trim().Length > МаксимальнаяДлинаКраткогоНазвания)
        {
            return BadRequest(
                new { error = $"Краткое название длиннее {МаксимальнаяДлинаКраткогоНазвания} символов." });
        }

        if (request.СтранаПроисхождения?.Trim().Length > МаксимальнаяДлинаСтраны)
        {
            return BadRequest(
                new { error = $"Страна происхождения длиннее {МаксимальнаяДлинаСтраны} символов." });
        }

        if (request.Описание?.Trim().Length > МаксимальнаяДлинаОписания)
        {
            return BadRequest(
                new { error = $"Описание длиннее {МаксимальнаяДлинаОписания} символов." });
        }

        if (request.ЦенаЗакупочная is < 0
            || request.ЦенаПродажная is < 0
            || request.ЦенаОптовая is < 0)
        {
            return BadRequest(new { error = "Цены не могут быть отрицательными." });
        }

        if (request.МинимальныйОстаток is < 0
            || request.МаксимальныйОстаток is < 0
            || request.СрокГодности is < 0)
        {
            return BadRequest(new { error = "Остатки и срок годности не могут быть отрицательными." });
        }

        if (request.МинимальныйОстаток is decimal min
            && request.МаксимальныйОстаток is decimal max
            && max < min)
        {
            return BadRequest(
                new { error = "Максимальный остаток не может быть меньше минимального." });
        }

        if (request.Характеристики is not null)
        {
            foreach (var characteristic in request.Характеристики)
            {
                if (characteristic.ХарактеристикаId <= 0)
                {
                    return BadRequest(new { error = "У характеристики не задан идентификатор." });
                }

                if (characteristic.Значение?.Trim().Length > МаксимальнаяДлинаЗначенияХарактеристики)
                {
                    return BadRequest(new
                    {
                        error = $"Значение характеристики длиннее {МаксимальнаяДлинаЗначенияХарактеристики} символов.",
                    });
                }
            }
        }

        var current = await _номенклатура.GetCardAsync(id);

        if (current is null)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        if (request.БазоваяЕдИзмId != current.БазоваяЕдИзмId
            && await _номенклатура.HasMovementsAsync(id))
        {
            return BadRequest(new
            {
                error = "Нельзя менять базовую единицу: по позиции уже есть движения прихода/расхода.",
            });
        }

        var updated = await _номенклатура.UpdateCardAsync(id, request);

        if (!updated)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        if (!string.IsNullOrWhiteSpace(request.Название))
        {
            try
            {
                using var embeddingTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var vector = await _embeddings.GetEmbeddingAsync(
                    request.Название.Trim(),
                    embeddingTimeout.Token);
                await _номенклатура.UpdateVectorAsync(id, new Vector(vector));
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Вектор после сохранения карточки позиции {Id} не пересчитан",
                    id);
            }
        }

        return NoContent();
    }

    /// <summary>Частичное изменение полей номенклатуры (PATCH).</summary>
    [HttpPatch("{id:int}")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] ИзменитьНоменклатуруDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        if (request.Название is { Length: > МаксимальнаяДлинаНазвания })
        {
            return BadRequest(
                new { error = $"Название длиннее {МаксимальнаяДлинаНазвания} символов." });
        }

        if (request.ЦенаЗакупочная is < 0 || request.ЦенаПродажная is < 0)
        {
            return BadRequest(new { error = "Цены не могут быть отрицательными." });
        }

        var updated = await _номенклатура.UpdateAsync(id, request);

        if (!updated)
        {
            return NotFound();
        }

        // Если меняли название — пересчитаем вектор (как при создании).
        if (!string.IsNullOrWhiteSpace(request.Название))
        {
            try
            {
                using var embeddingTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var vector = await _embeddings.GetEmbeddingAsync(request.Название.Trim(), embeddingTimeout.Token);
                await _номенклатура.UpdateVectorAsync(id, new Vector(vector));
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Вектор после изменения позиции {Id} не пересчитан", id);
            }
        }

        return NoContent();
    }

    /// <summary>Характеристики вида номенклатуры (для динамической секции формы).</summary>
    [HttpGet("kinds/{видId:int}/characteristics")]
    public async Task<ActionResult<IReadOnlyList<ХарактеристикаВидаDto>>> Characteristics(
        int видId)
    {
        return Ok(await _номенклатура.GetCharacteristicsAsync(видId));
    }

    /// <summary>
    /// Создание номенклатуры «на лету»: карточка + значения характеристик
    /// в одной транзакции. Код должен быть уникальным (иначе 409).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<ActionResult> Create([FromBody] СоздатьНоменклатуруRequest? request)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var ошибки = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Код))
        {
            ошибки.Add("Код обязателен.");
        }
        else if (request.Код.Trim().Length > МаксимальнаяДлинаКода)
        {
            ошибки.Add($"Код длиннее {МаксимальнаяДлинаКода} символов.");
        }

        if (string.IsNullOrWhiteSpace(request.Название))
        {
            ошибки.Add("Название обязательно.");
        }
        else if (request.Название.Trim().Length > МаксимальнаяДлинаНазвания)
        {
            ошибки.Add($"Название длиннее {МаксимальнаяДлинаНазвания} символов.");
        }

        if (request.Артикул?.Trim().Length > МаксимальнаяДлинаАртикула)
        {
            ошибки.Add($"Артикул длиннее {МаксимальнаяДлинаАртикула} символов.");
        }

        if (request.КраткоеНазвание?.Trim().Length > МаксимальнаяДлинаКраткогоНазвания)
        {
            ошибки.Add(
                $"Краткое название длиннее {МаксимальнаяДлинаКраткогоНазвания} символов.");
        }

        if (request.ТипId < 1)
        {
            ошибки.Add("Тип номенклатуры обязателен.");
        }

        if (request.ЦенаЗакупочная is < 0 || request.ЦенаПродажная is < 0)
        {
            ошибки.Add("Цены не могут быть отрицательными.");
        }

        if (request.Характеристики.Count > 0 && request.ВидНоменклатурыId is null)
        {
            ошибки.Add("Характеристики допустимы только при выбранном виде номенклатуры.");
        }

        var дубли = request.Характеристики
            .GroupBy(item => item.ХарактеристикаId)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        if (дубли.Count > 0)
        {
            ошибки.Add(
                $"Характеристики указаны дважды: {string.Join(", ", дубли)}.");
        }

        if (дубли.Count == 0
            && ошибки.Count == 0
            && request.ВидНоменклатурыId is int видId)
        {
            ошибки.AddRange(await ValidateCharacteristicsAsync(видId, request));
        }

        if (ошибки.Count > 0)
        {
            return BadRequest(new { error = "Проверьте поля.", details = ошибки });
        }

        try
        {
            var id = await _номенклатура.CreateAsync(request);

            // Пишем вектор сразу, чтобы новая позиция попадала в векторный поиск.
            try
            {
                using var embeddingTimeout = new CancellationTokenSource(
                    TimeSpan.FromSeconds(10));

                var vector = await _embeddings.GetEmbeddingAsync(
                    request.Название.Trim(), embeddingTimeout.Token);

                await _номенклатура.UpdateVectorAsync(id, new Vector(vector));
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Эмбеддинг новой позиции {Id} не посчитан — достроит backfill",
                    id);
            }

            return Created(
                $"/api/nomenclature/{id}",
                new
                {
                    id,
                    код = request.Код.Trim(),
                    название = request.Название.Trim(),
                });
        }
        catch (PostgresException exception) when (PostgresErrors.IsUniqueViolation(exception))
        {
            return Conflict(new
            {
                error = "Позиция с таким кодом уже существует.",
                код = request.Код.Trim(),
            });
        }
        catch (PostgresException exception) when (PostgresErrors.IsConstraintViolation(exception))
        {
            _logger.LogWarning(exception, "Создание номенклатуры: нарушена ссылка");

            return BadRequest(new
            {
                error = "Связанный справочник не найден.",
                details = new[]
                {
                    "Проверьте единицу измерения, тип, группу и вид номенклатуры.",
                },
            });
        }
        catch (PostgresException exception) when (PostgresErrors.IsStringTooLong(exception))
        {
            _logger.LogWarning(exception, "Создание номенклатуры: значение слишком длинное");

            return BadRequest(new
            {
                error = "Значение не помещается в поле базы данных.",
                details = new[] { "Сократите название, код или артикул." },
            });
        }
        catch (PostgresException exception) when (PostgresErrors.IsTriggerRejection(exception))
        {
            _logger.LogWarning(
                exception, "Создание номенклатуры отклонено базой (SQLSTATE {SqlState})",
                exception.SqlState);

            return BadRequest(new
            {
                error = "База данных отклонила значения.",
                details = new[] { exception.Message },
            });
        }
        catch (PostgresException exception)
        {
            _logger.LogError(exception, "Создание номенклатуры: ошибка SQLSTATE {SqlState}",
                exception.SqlState);

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = "Ошибка базы данных при создании позиции." });
        }
    }

    private async Task<IEnumerable<string>> ValidateCharacteristicsAsync(
        int видId,
        СоздатьНоменклатуруRequest request)
    {
        var ошибки = new List<string>();
        var allowed = await _номенклатура.GetCharacteristicsAsync(видId);
        var provided = request.Характеристики
            .GroupBy(item => item.ХарактеристикаId)
            .ToDictionary(group => group.Key, group => group.First().Значение.Trim());

        foreach (var unknown in provided.Keys.Where(id => allowed.All(item => item.Id != id)))
        {
            ошибки.Add($"Характеристика {unknown} не принадлежит выбранному виду.");
        }

        foreach (var characteristic in allowed.Where(item => item.Обязательный))
        {
            if (!provided.TryGetValue(characteristic.Id, out var value)
                || string.IsNullOrWhiteSpace(value))
            {
                ошибки.Add($"Характеристика «{characteristic.Название}» обязательна.");
                continue;
            }

            var details = ValidateValue(characteristic, value);

            if (details is not null)
            {
                ошибки.Add(details);
            }
        }

        foreach (var (characteristicId, value) in provided)
        {
            var characteristic = allowed.FirstOrDefault(item => item.Id == characteristicId);

            if (characteristic is null || characteristic.Обязательный
                || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var details = ValidateValue(characteristic, value);

            if (details is not null)
            {
                ошибки.Add(details);
            }
        }

        return ошибки;
    }

    private static string? ValidateValue(ХарактеристикаВидаDto characteristic, string value)
    {
        switch (characteristic.ТипЗначения)
        {
            case "List":
                if (characteristic.СписокЗначений.Count > 0
                    && !characteristic.СписокЗначений.Contains(value))
                {
                    return $"«{characteristic.Название}»: значение «{value}» не из списка.";
                }

                return null;

            case "Number":
                if (!decimal.TryParse(
                        value,
                        System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var number))
                {
                    return $"«{characteristic.Название}»: ожидается число.";
                }

                if ((characteristic.Минимум is decimal min && number < min)
                    || (characteristic.Максимум is decimal max && number > max))
                {
                    return $"«{characteristic.Название}»: значение вне диапазона.";
                }

                return null;

            case "Text":
                if (characteristic.МаксимальнаяДлина is int length && value.Length > length)
                {
                    return $"«{characteristic.Название}»: длиннее {length} символов.";
                }

                return null;

            default:
                return null;
        }
    }

    /// <summary>
    /// Прозрачный лексический поиск, когда векторный отключён (Ollama:Enabled=false).
    /// Форма ответа совпадает с <c>GET /api/nomenclature/search</c>.
    /// </summary>
    private async Task<List<object>> LexicalSearchAsync(string text, int limit)
    {
        var rows = await _номенклатура.QuickSearchAsync(text, limit);

        return rows
            .Select(row => (object)new
            {
                row.Id,
                name = row.Название,
                // Приводим к шкале косинуса 0..1, как у векторного ответа.
                score = Math.Round((double)FuzzyMatcher.Similarity(text, row.Название) / 100, 4),
            })
            .ToList();
    }

    /// <summary>Запас ближайших по косинусу кандидатов для гибридной пересортировки.</summary>
    private static int CandidatePool(int limit) => Math.Clamp(limit * 10, 20, 100);

    /// <summary>Гибридный скор: косинус 50% + Левенштейн 50%, числа из разных диапазонов отсекаются.</summary>
    private static List<НоменклатураКандидатDto> ScoreCandidates(
        string text,
        IReadOnlyList<НоменклатураВекторDto> rows,
        int limit) =>
        rows
            .Where(row => !FuzzyMatcher.NumbersConflict(text, row.Название))
            .Select(row =>
            {
                var cosine = row.Cosine ?? 0;
                var lexical = FuzzyMatcher.Similarity(text, row.Название);

                return new НоменклатураКандидатDto(
                    row.Id,
                    row.Название,
                    row.ЦенаПродажная,
                    Math.Round(cosine * 50 + lexical * 0.5, 1),
                    Math.Round(cosine, 3),
                    lexical);
            })
            .OrderByDescending(item => item.Score)
            .Take(Math.Clamp(limit, 1, 20))
            .ToList();

    /// <summary>Лексический fallback для всего батча: сеть не трогаем.</summary>
    private async Task<List<CandidatesBatchItem>> LexicalBatchAsync(
        IReadOnlyList<string> queries,
        int limit)
    {
        var results = new List<CandidatesBatchItem>(queries.Count);

        foreach (var query in queries)
        {
            results.Add(new CandidatesBatchItem(
                query, await LexicalCandidatesAsync(query, limit)));
        }

        return results;
    }

    /// <summary>Лексический fallback: новые позиции без вектора всё равно находятся.</summary>
    private async Task<List<НоменклатураКандидатDto>> LexicalCandidatesAsync(string text, int limit)
    {
        var rows = await _номенклатура.QuickSearchAsync(text, limit);
        var terms = BuildSearchTerms(text);

        // Целая фраза не нашлась (длинное название из накладной) — ищем по словам.
        if (rows.Count == 0 && terms.Count > 0)
        {
            rows = await _номенклатура.QuickSearchAnyAsync(terms, Math.Clamp(limit, 1, 20));
        }

        return rows
            .Where(row => !FuzzyMatcher.NumbersConflict(text, row.Название))
            .Select(row =>
            {
                var lexical = Math.Max(
                    FuzzyMatcher.Similarity(text, row.Название),
                    Coverage(terms, row.Название));

                if (FuzzyMatcher.ContainsAllNumbers(text, row.Название))
                {
                    lexical = Math.Min(100, lexical + 15);
                }

                return new НоменклатураКандидатDto(
                    row.Id,
                    row.Название,
                    row.ЦенаПродажная,
                    Math.Round(lexical * 0.5, 1),
                    null,
                    lexical);
            })
            .OrderByDescending(item => item.Score)
            .Take(Math.Clamp(limit, 1, 20))
            .ToList();
    }

    /// <summary>
    /// Слова для поиска: буквы и цифры по отдельности, «ё» → «е», без служебных
    /// слов и единиц. У длинных слов берётся основа из 4 букв: «уголок» → «угол»
    /// находит «Уголки», «плёнка» → «плен» находит «Плёнка».
    /// </summary>
    private static IReadOnlyList<string> BuildSearchTerms(string text)
    {
        var normalized = text.ToLowerInvariant().Replace('ё', 'е');
        var terms = new List<string>(8);

        foreach (Match match in SearchTermRegex.Matches(normalized))
        {
            var token = match.Value;

            // Одиночные цифры важны («болт 8x60»), одиночные буквы — нет.
            if ((token.Length < 2 && !char.IsDigit(token[0]))
                || SearchStopWords.Contains(token))
            {
                continue;
            }

            var term = token.Length >= 5 && !token.All(char.IsDigit)
                ? token[..4]
                : token;

            if (!terms.Contains(term))
            {
                terms.Add(term);
            }

            if (terms.Count == 8)
            {
                break;
            }
        }

        return terms;
    }

    /// <summary>Доля слов запроса, найденных в названии: 0…100.</summary>
    private static int Coverage(IReadOnlyList<string> terms, string name)
    {
        if (terms.Count == 0)
        {
            return 0;
        }

        var normalized = name.ToLowerInvariant().Replace('ё', 'е');
        var matched = terms.Count(term => normalized.Contains(term, StringComparison.Ordinal));

        return (int)Math.Round(matched * 100.0 / terms.Count);
    }

    private static readonly Regex SearchTermRegex =
        new(@"\p{L}+|\p{N}+", RegexOptions.Compiled);

    private static readonly HashSet<string> SearchStopWords = new(StringComparer.Ordinal)
    {
        "для", "или", "при", "под", "над", "без", "что", "это", "как", "все",
        "шт", "мм", "см", "кг", "гр", "м", "м2", "м3",
    };
}

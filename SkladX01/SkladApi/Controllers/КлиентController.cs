using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;
using System.Text.RegularExpressions;

namespace SkladApi.Controllers;

[ApiController]
[Route("api/clients")]
[Authorize(Roles = AppRoles.AdminOrStorekeeper)]
public class КлиентController : ControllerBase
{
    private static readonly string[] AllowedSort = ["id", "alias", "name", "phone", "city"];
    private static readonly string[] AllowedDir = ["asc", "desc"];

    private readonly IКлиентRepository _клиентRepository;
    private readonly IMеткаРасчетRepository _меткаРасчетRepository;
    private readonly IОтпущенныйТоварRepository _отпущенныйТоварRepository;
    private readonly IПринятыеДеньгиRepository _принятыеДеньгиRepository;
    private readonly IClientVoiceSearchService _voiceSearch;
    private readonly IAuditService _auditService;
    private readonly SkladContext _context;
    private readonly ILogger<КлиентController> _logger;
    private readonly ICounterpartyAccessService? _counterpartyAccess;
    private readonly ICounterpartyService? _counterpartyService;

    public КлиентController(
        IКлиентRepository клиентRepository,
        IMеткаРасчетRepository меткаРасчетRepository,
        IОтпущенныйТоварRepository отпущенныйТоварRepository,
        IПринятыеДеньгиRepository принятыеДеньгиRepository,
        IClientVoiceSearchService voiceSearch,
        IAuditService auditService,
        SkladContext context,
        ILogger<КлиентController> logger,
        ICounterpartyAccessService? counterpartyAccess = null,
        ICounterpartyService? counterpartyService = null)
    {
        _клиентRepository = клиентRepository;
        _меткаРасчетRepository = меткаРасчетRepository;
        _отпущенныйТоварRepository = отпущенныйТоварRepository;
        _принятыеДеньгиRepository = принятыеДеньгиRepository;
        _voiceSearch = voiceSearch;
        _auditService = auditService;
        _context = context;
        _logger = logger;
        _counterpartyAccess = counterpartyAccess;
        _counterpartyService = counterpartyService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<КлиентDto>>> GetClients(
        [FromQuery] string? phone = null,
        [FromQuery] string? alias = null,
        [FromQuery] string? city = null,
        [FromQuery] string? q = null,
        [FromQuery] string? sort = null,
        [FromQuery] string? dir = null,
        [FromQuery] bool activeOnly = false)
    {
        var sortKey = (sort ?? "alias").Trim().ToLowerInvariant();
        if (!AllowedSort.Contains(sortKey))
        {
            return BadRequest(new
            {
                error = "unknown sort",
                allowed = AllowedSort,
            });
        }

        var dirKey = (dir ?? "asc").Trim().ToLowerInvariant();
        if (!AllowedDir.Contains(dirKey))
        {
            return BadRequest(new
            {
                error = "unknown dir",
                allowed = AllowedDir,
            });
        }

        var clients = await _клиентRepository.GetAllAsync(
            phone, alias, city, q, sortKey, dirKey == "desc", activeOnly);

        return Ok(clients);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<КлиентDto>> GetClient(int id)
    {
        var client = await _клиентRepository.GetByIdAsync(id);

        return client is null ? NotFound() : Ok(client);
    }

    /// <summary>Создаёт нового клиента. Доступно администратору и кладовщику по флагу.</summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<КлиентDto>> CreateClient(
        [FromBody] СохранитьКлиентаDto? dto,
        CancellationToken cancellationToken)
    {
        if (_counterpartyAccess is null || _counterpartyService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError);
        }

        if (!_counterpartyAccess.IsAuthenticated(User))
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        var permissions = await _counterpartyAccess.GetPermissionsAsync(User, cancellationToken);

        if (!permissions.МожноСоздаватьКлиентов)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Создание клиентов запрещено администратором." });
        }

        var result = await _counterpartyService.CreateClientAsync(dto, cancellationToken);

        return MapClientResult(result, created: true);
    }

    /// <summary>Редактирует клиента. Доступно только администратору.</summary>
    [HttpPut("{id:int}")]
    [Authorize]
    public async Task<ActionResult<КлиентDto>> UpdateClient(
        int id,
        [FromBody] СохранитьКлиентаDto? dto,
        CancellationToken cancellationToken)
    {
        if (_counterpartyAccess is null || _counterpartyService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError);
        }

        if (!_counterpartyAccess.IsAuthenticated(User))
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        var permissions = await _counterpartyAccess.GetPermissionsAsync(User, cancellationToken);

        if (!permissions.МожноРедактироватьКлиентов)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Редактирование клиентов доступно только администратору." });
        }

        var result = await _counterpartyService.UpdateClientAsync(id, dto, cancellationToken);

        return MapClientResult(result, created: false);
    }

    [HttpGet("{id:int}/summary")]
    public async Task<ActionResult<КлиентSummaryDto>> GetClientSummary(int id)
    {
        var summary = await _клиентRepository.GetSummaryAsync(id);

        return summary is null ? NotFound() : Ok(summary);
    }

    [HttpGet("{id:int}/marks")]
    public async Task<ActionResult<IReadOnlyList<МеткаРасчетDto>>> GetClientMarks(int id)
    {
        var marks = await _меткаРасчетRepository.GetByClientIdAsync(id);

        return Ok(marks);
    }

    [HttpGet("marks/{dealId:guid}/products")]
    public async Task<ActionResult<IReadOnlyList<ОтпущенныйТоварDto>>> GetDealProducts(Guid dealId)
    {
        var products = await _отпущенныйТоварRepository.GetByDealIdAsync(dealId);

        return Ok(products);
    }

    [HttpGet("marks/{dealId:guid}/payments")]
    public async Task<ActionResult<IReadOnlyList<ПринятыеДеньгиDto>>> GetDealPayments(Guid dealId)
    {
        var payments = await _принятыеДеньгиRepository.GetByDealIdAsync(dealId);

        return Ok(payments);
    }

    /// <summary>Строки накладной для окна редактирования.</summary>
    [HttpGet("marks/{dealId:guid}/products/{id:int}/rows")]
    public async Task<ActionResult<IReadOnlyList<СтрокаНакладнойDto>>> GetInvoiceRows(
        Guid dealId,
        int id,
        CancellationToken cancellationToken)
    {
        var belongs = await _отпущенныйТоварRepository.InvoiceBelongsToDealAsync(
            dealId, id, cancellationToken);

        if (!belongs)
        {
            return NotFound();
        }

        var rows = await _отпущенныйТоварRepository.GetRowsAsync(id, cancellationToken);

        return Ok(rows);
    }

    /// <summary>
    /// Меняет количество и цену строк накладной. Сумма пересчитывается,
    /// добавление и удаление строк не поддерживается.
    /// </summary>
    [HttpPut("marks/{dealId:guid}/products/{id:int}")]
    public async Task<ActionResult<IReadOnlyList<СтрокаНакладнойDto>>> UpdateInvoiceRows(
        Guid dealId,
        int id,
        [FromBody] ОбновитьНакладнуюDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto?.Строки is not { Count: > 0 })
        {
            return BadRequest(new { error = "Нужна хотя бы одна строка." });
        }

        if (dto.Строки.Any(row => row.Количество == 0))
        {
            return BadRequest(new { error = "Количество не может быть нулевым." });
        }

        if (dto.Строки.Any(row => row.Цена < 0))
        {
            return BadRequest(new { error = "Цена не может быть отрицательной." });
        }

        if (dto.Строки.Select(row => row.Id).Distinct().Count() != dto.Строки.Count)
        {
            return BadRequest(new { error = "Строки не должны повторяться." });
        }

        var belongs = await _отпущенныйТоварRepository.InvoiceBelongsToDealAsync(
            dealId, id, cancellationToken);

        if (!belongs)
        {
            return NotFound();
        }

        var oldRows = await _отпущенныйТоварRepository.GetRowsAsync(id, cancellationToken);
        var oldById = oldRows.ToDictionary(row => row.Id);

        var changes = new List<(int Id, decimal Quantity, decimal Price, decimal Sum)>();

        foreach (var patch in dto.Строки)
        {
            if (!oldById.TryGetValue(patch.Id, out var old))
            {
                return NotFound();
            }

            var sum = Math.Round(
                patch.Количество * patch.Цена, 2, MidpointRounding.AwayFromZero);

            if (old.Количество == patch.Количество
                && old.Цена == patch.Цена
                && old.Сумма == sum)
            {
                continue;
            }

            changes.Add((patch.Id, patch.Количество, patch.Цена, sum));
        }

        if (changes.Count > 0)
        {
            foreach (var change in changes)
            {
                var entity = new Расход { Id = change.Id };
                _context.Расходы.Attach(entity);
                entity.Quantity = change.Quantity;
                entity.Price = change.Price;
                entity.Sum = change.Sum;

                var entry = _context.Entry(entity);
                entry.Property(e => e.Quantity).IsModified = true;
                entry.Property(e => e.Price).IsModified = true;
                entry.Property(e => e.Sum).IsModified = true;
            }

            var changeById = changes.ToDictionary(change => change.Id);

            var oldSnapshot = oldRows.Select(row => new
            {
                id = row.Id,
                nomenclatureId = row.НоменклатураId,
                quantity = row.Количество,
                price = row.Цена,
                sum = row.Сумма,
            }).ToList();

            var newSnapshot = oldRows.Select(row =>
            {
                if (changeById.TryGetValue(row.Id, out var change))
                {
                    return new
                    {
                        id = row.Id,
                        nomenclatureId = row.НоменклатураId,
                        quantity = change.Quantity,
                        price = change.Price,
                        sum = change.Sum,
                    };
                }

                return new
                {
                    id = row.Id,
                    nomenclatureId = row.НоменклатураId,
                    quantity = row.Количество,
                    price = row.Цена,
                    sum = row.Сумма,
                };
            }).ToList();

            await _auditService.LogChangeAsync(
                AuditEntityTypes.Invoice,
                id,
                AuditActions.Update,
                oldSnapshot,
                newSnapshot,
                cancellationToken);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                return Conflict(new { error = "Не удалось сохранить строки накладной." });
            }
        }

        var updated = await _отпущенныйТоварRepository.GetRowsAsync(id, cancellationToken);

        return Ok(updated);
    }

    /// <summary>
    /// Создаёт накладную клиента: шапку и строки в одной транзакции.
    /// </summary>
    [HttpPost("marks/{dealId:guid}/products")]
    public async Task<ActionResult<ОтпущенныйТоварDto>> CreateInvoice(
        Guid dealId,
        [FromBody] СоздатьНакладнуюDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto?.Строки is not { Count: > 0 })
        {
            return BadRequest(new { error = "Нужна хотя бы одна строка." });
        }

        if (dto.Строки.Any(row => row.Количество <= 0))
        {
            return BadRequest(new { error = "Количество должно быть больше нуля." });
        }

        if (dto.Строки.Any(row => row.Цена < 0))
        {
            return BadRequest(new { error = "Цена не может быть отрицательной." });
        }

        if (dto.Комментарий?.Length > 500)
        {
            return BadRequest(new { error = "Комментарий длиннее 500 символов." });
        }

        СозданиеНакладнойРезультат result;

        try
        {
            result = await _отпущенныйТоварRepository.CreateAsync(
                dealId,
                dto.Дата,
                dto.Комментарий,
                dto.Строки,
                dto.Возврат,
                cancellationToken);
        }
        catch (PostgresException exception) when (PostgresErrors.IsConstraintViolation(exception))
        {
            _logger.LogWarning(
                exception,
                "Накладная отклонена ограничениями БД (сделка {DealId})",
                dealId);

            return Conflict(new
            {
                error = "Данные накладной нарушают ограничения базы.",
                detail = exception.Message,
            });
        }
        catch (PostgresException exception) when (PostgresErrors.IsTriggerRejection(exception))
        {
            _logger.LogWarning(
                exception,
                "Накладная отклонена базой (сделка {DealId}, SQLSTATE {SqlState})",
                dealId,
                exception.SqlState);

            return BadRequest(new { error = exception.Message });
        }
        catch (PostgresException exception)
        {
            _logger.LogError(
                exception,
                "Не удалось создать накладную для сделки {DealId}",
                dealId);

            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "База данных недоступна: проверьте PostgreSQL.", detail = exception.Message });
        }

        return result.Статус switch
        {
            СозданиеНакладнойСтатус.Успех =>
                StatusCode(StatusCodes.Status201Created, result.Накладная),
            СозданиеНакладнойСтатус.СделкаНеНайдена => NotFound(),
            СозданиеНакладнойСтатус.НоменклатураНеНайдена =>
                BadRequest(new
                {
                    error = $"Номенклатура {result.НоменклатураId} не найдена.",
                }),
            СозданиеНакладнойСтатус.НетСклада => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "Склад не настроен." }),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = "Не удалось сохранить накладную." }),
        };
    }

    /// <summary>Принимает деньги от клиента по сделке.</summary>
    [HttpPost("marks/{dealId:guid}/payments")]
    public async Task<ActionResult<ПринятыеДеньгиDto>> CreatePayment(
        Guid dealId,
        [FromBody] СоздатьПлатежDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto is null)
        {
            return BadRequest(new { error = "Нужна сумма платежа." });
        }

        if (dto.Сумма <= 0)
        {
            return BadRequest(new { error = "Сумма должна быть больше нуля." });
        }

        if (dto.СпособОплаты is < 1 or > 3)
        {
            return BadRequest(new
            {
                error = "Способ оплаты: 1 — наличные, 2 — безналичный расчёт, 3 — банковская карта.",
            });
        }

        if (dto.НомерДокумента?.Trim().Length > 30)
        {
            return BadRequest(new { error = "Номер документа длиннее 30 символов." });
        }

        if (dto.Комментарий?.Trim().Length > 500)
        {
            return BadRequest(new { error = "Комментарий длиннее 500 символов." });
        }

        СозданиеПлатежаРезультат result;

        try
        {
            result = await _принятыеДеньгиRepository.CreateAsync(
                dealId, dto, cancellationToken);
        }
        catch (PostgresException exception) when (PostgresErrors.IsConstraintViolation(exception))
        {
            _logger.LogWarning(
                exception,
                "Платёж отклонён ограничениями БД (сделка {DealId})",
                dealId);

            return Conflict(new
            {
                error = "Данные платежа нарушают ограничения базы.",
                detail = exception.Message,
            });
        }
        catch (PostgresException exception) when (PostgresErrors.IsTriggerRejection(exception))
        {
            _logger.LogWarning(
                exception,
                "Платёж отклонён базой (сделка {DealId}, SQLSTATE {SqlState})",
                dealId,
                exception.SqlState);

            return BadRequest(new { error = exception.Message });
        }
        catch (PostgresException exception)
        {
            _logger.LogError(
                exception,
                "Не удалось принять платёж по сделке {DealId}",
                dealId);

            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "База данных недоступна: проверьте PostgreSQL.", detail = exception.Message });
        }

        return result.Статус switch
        {
            СозданиеПлатежаСтатус.Успех =>
                StatusCode(StatusCodes.Status201Created, result.Платеж),
            СозданиеПлатежаСтатус.СделкаНеНайдена => NotFound(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = "Не удалось сохранить платёж." }),
        };
    }

    /// <summary>Меняет только сумму платежа; остальные реквизиты неизменны.</summary>
    [HttpPut("marks/{dealId:guid}/payments/{id:int}")]
    public async Task<ActionResult<ПринятыеДеньгиDto>> UpdatePayment(
        Guid dealId,
        int id,
        [FromBody] ОбновитьПлатежDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto is null)
        {
            return BadRequest(new { error = "Нужна новая сумма платежа." });
        }

        if (dto.Сумма < 0)
        {
            return BadRequest(new { error = "Сумма не может быть отрицательной." });
        }

        var old = await _принятыеДеньгиRepository.GetByIdAsync(
            dealId, id, cancellationToken);

        if (old is null)
        {
            return NotFound();
        }

        if (old.Сумма == dto.Сумма)
        {
            return Ok(old);
        }

        var entity = new Деньги { Id = id };
        _context.Деньги.Attach(entity);
        entity.Sum = dto.Сумма;
        _context.Entry(entity).Property(e => e.Sum).IsModified = true;

        await _auditService.LogChangeAsync(
            AuditEntityTypes.Payment,
            id,
            AuditActions.Update,
            new { sum = old.Сумма },
            new { sum = dto.Сумма },
            cancellationToken);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "Не удалось сохранить сумму платежа." });
        }

        return Ok(new ПринятыеДеньгиDto
        {
            Id = old.Id,
            Дата = old.Дата,
            Сумма = dto.Сумма,
            СделкаId = old.СделкаId,
            СпособОплаты = old.СпособОплаты,
            НомерДокумента = old.НомерДокумента,
            Комментарий = old.Комментарий,
            ОперацияТип = old.ОперацияТип,
        });
    }

    /// <summary>
    /// Удаляет ошибочную накладную. Строки Расход удаляются каскадом
    /// (FK_Расход_Накладная ON DELETE CASCADE), поэтому остатки
    /// пересчитываются автоматически. Удаление фиксируется в AuditLog.
    /// </summary>
    [HttpDelete("marks/{dealId:guid}/products/{id:int}")]
    public async Task<IActionResult> DeleteInvoice(
        Guid dealId,
        int id,
        CancellationToken cancellationToken)
    {
        var belongs = await _отпущенныйТоварRepository.InvoiceBelongsToDealAsync(
            dealId, id, cancellationToken);

        if (!belongs)
        {
            return NotFound();
        }

        var rows = await _отпущенныйТоварRepository.GetRowsAsync(id, cancellationToken);

        var snapshot = rows.Select(row => new
        {
            id = row.Id,
            nomenclatureId = row.НоменклатураId,
            quantity = row.Количество,
            price = row.Цена,
            sum = row.Сумма,
        }).ToList();

        var entity = new НакладнаяРасход { Id = id };
        _context.НакладныеРасходы.Attach(entity);
        _context.НакладныеРасходы.Remove(entity);

        await _auditService.LogChangeAsync(
            AuditEntityTypes.Invoice,
            id,
            AuditActions.Delete,
            snapshot,
            null,
            cancellationToken);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "Не удалось удалить накладную." });
        }

        return NoContent();
    }

    /// <summary>
    /// Удаляет ошибочный платёж. Удаление фиксируется в AuditLog.
    /// </summary>
    [HttpDelete("marks/{dealId:guid}/payments/{id:int}")]
    public async Task<IActionResult> DeletePayment(
        Guid dealId,
        int id,
        CancellationToken cancellationToken)
    {
        var old = await _принятыеДеньгиRepository.GetByIdAsync(
            dealId, id, cancellationToken);

        if (old is null)
        {
            return NotFound();
        }

        var entity = new Деньги { Id = id };
        _context.Деньги.Attach(entity);
        _context.Деньги.Remove(entity);

        await _auditService.LogChangeAsync(
            AuditEntityTypes.Payment,
            id,
            AuditActions.Delete,
            new { sum = old.Сумма, operationType = old.ОперацияТип },
            null,
            cancellationToken);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "Не удалось удалить платёж." });
        }

        return NoContent();
    }

    [HttpPost("{id:int}/marks")]
    [HttpPost("{id:int}/deals")]
    public async Task<ActionResult<МеткаРасчетDto>> CreateDeal(
        int id,
        [FromBody] CreateDealRequest? request)
    {
        var client = await _клиентRepository.GetByIdAsync(id);
        if (client is null)
        {
            return NotFound(new { error = "client not found", clientId = id });
        }

        var number = string.IsNullOrWhiteSpace(request?.Номер)
            ? null
            : request.Номер.Trim();

        if (number is not null)
        {
            if (number.Length > 20)
            {
                return BadRequest(new
                {
                    error = "Номер сделки длиннее 20 символов.",
                });
            }

            // R-000000/P-000000 выдают последовательности БД: ручной ввод сломал бы нумерацию.
            if (Regex.IsMatch(number, @"^(R|P)-\d{6}$", RegexOptions.IgnoreCase))
            {
                return BadRequest(new
                {
                    error = "Номер вида R-000000 или P-000000 выдаётся автоматически. " +
                            "Оставьте поле пустым или укажите другой номер.",
                });
            }
        }

        var comment = string.IsNullOrWhiteSpace(request?.Комментарий)
            ? null
            : request.Комментарий.Trim();

        if (comment?.Length > 500)
        {
            return BadRequest(new
            {
                error = "Комментарий длиннее 500 символов.",
            });
        }

        try
        {
            var deal = await _меткаРасчетRepository.CreateAsync(
                id, request?.Дата, comment, number);

            return Created($"/api/clients/{id}/marks/{deal.Id}", deal);
        }
        catch (PostgresException exception) when (PostgresErrors.IsUniqueViolation(exception))
        {
            return Conflict(new
            {
                error = "Сделка с таким номером уже существует.",
            });
        }
    }

    /// <summary>Поиск клиента по продиктованному тексту.</summary>
    [HttpPost("voice-search")]
    public async Task<ActionResult<IReadOnlyList<ClientCandidate>>> SearchClientsByVoice(
        [FromBody] ClientVoiceQuery? query,
        CancellationToken cancellationToken)
    {
        var text = query?.RawText?.Trim();

        if (string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "Голосовой текст пуст." });
        }

        if (text.Length > ClientVoiceSearchService.MaxTextLength)
        {
            return BadRequest(new
            {
                error = $"Текст длиннее {ClientVoiceSearchService.MaxTextLength} символов.",
            });
        }

        var candidates = await _voiceSearch.SearchAsync(text, cancellationToken);

        return Ok(candidates);
    }

    private ActionResult<КлиентDto> MapClientResult(
        CounterpartyWriteResult<КлиентDto> result,
        bool created) =>
        result.Status switch
        {
            CounterpartyWriteStatus.Ok when created =>
                CreatedAtAction(nameof(GetClient), new { id = result.Value!.Id }, result.Value),
            CounterpartyWriteStatus.Ok => Ok(result.Value),
            CounterpartyWriteStatus.NotFound =>
                NotFound(new { error = result.Error ?? "Клиент не найден." }),
            CounterpartyWriteStatus.ValidationError =>
                BadRequest(new { error = result.Error }),
            CounterpartyWriteStatus.Conflict =>
                Conflict(new { error = result.Error }),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = result.Error ?? "Не удалось сохранить клиента." }),
        };
}

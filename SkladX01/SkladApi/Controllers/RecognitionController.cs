using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SkladApi.Dtos;
using SkladApi.Services;

namespace SkladApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = AppRoles.AdminOrStorekeeper)]
public class RecognitionController : ControllerBase
{
    private const long MaxImageBytes = 15 * 1024 * 1024;
    private const long MaxAudioBytes = 10 * 1024 * 1024;
    private const int MaxTextLength = 4000;

    private readonly IMultimodalRecognitionService _recognitionService;
    private readonly IWhisperTranscriber _whisper;
    private readonly ILogger<RecognitionController> _logger;

    public RecognitionController(
        IMultimodalRecognitionService recognitionService,
        IWhisperTranscriber whisper,
        ILogger<RecognitionController> logger)
    {
        _recognitionService = recognitionService;
        _whisper = whisper;
        _logger = logger;
    }

    /// <summary>
    /// Фото накладной + текст приёмщика «что фактически приняли» →
    /// шапка документа и позиции с количеством по документу и фактически принятым.
    /// Аудио (WAV 16 кГц, моно, 16 бит) по-прежнему принимается для старых клиентов.
    /// </summary>
    [HttpPost("parse")]
    [RequestSizeLimit(MaxImageBytes + MaxAudioBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxImageBytes + MaxAudioBytes + 1024 * 1024)]
    public async Task<ActionResult<ParsedDocumentDto>> ParseInvoice(
        IFormFile? image,
        IFormFile? audio,
        [FromForm] string? text,
        CancellationToken cancellationToken)
    {
        if ((image is null || image.Length == 0) && string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "Нужен файл фото или текст приёмщика." });
        }

        if (image is { Length: > 0 } && image.Length > MaxImageBytes)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new { error = $"Фото больше {MaxImageBytes / 1024 / 1024} МБ." });
        }

        if (audio is not null && audio.Length > 0 && audio.Length > MaxAudioBytes)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new { error = $"Аудио больше {MaxAudioBytes / 1024 / 1024} МБ." });
        }

        if (image is { Length: > 0 } && !IsImage(image))
        {
            return UnsupportedMediaTypeError(
                "Фото должно быть изображением (JPEG, PNG, WebP, HEIC).");
        }

        if (audio is not null && audio.Length > 0 && !IsAudio(audio))
        {
            return UnsupportedMediaTypeError(
                "Аудио должно быть WAV 16 кГц, моно, 16 бит — сконвертируйте запись на клиенте.");
        }

        var comment = text?.Trim();

        if (comment is { Length: > MaxTextLength })
        {
            return BadRequest(new { error = $"Текст длиннее {MaxTextLength} символов." });
        }

        _logger.LogInformation(
            "Распознавание: фото {ImageName} ({ImageSize} Б), аудио {AudioSize} Б, текст {TextLength} симв.",
            image?.FileName ?? "нет", image?.Length ?? 0, audio?.Length ?? 0, comment?.Length ?? 0);

        try
        {
            await using var imageStream = image is { Length: > 0 }
                ? image.OpenReadStream()
                : null;
            await using var audioStream = audio is { Length: > 0 }
                ? audio.OpenReadStream()
                : null;

            var document = await _recognitionService.RecognizeInvoiceAsync(
                imageStream, audioStream, comment, cancellationToken);

            return Ok(document);
        }
        catch (UnsupportedAudioFormatException exception)
        {
            _logger.LogWarning(exception, "Неподдерживаемый формат аудио");
            return UnsupportedMediaTypeError(exception.Message);
        }
        catch (UnsupportedImageFormatException exception)
        {
            _logger.LogWarning(exception, "Неподдерживаемый формат изображения");
            return UnsupportedMediaTypeError(exception.Message);
        }
        catch (WhisperUnavailableException exception)
        {
            _logger.LogError(exception, "Модель Whisper недоступна");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = exception.Message });
        }
        catch (AiFeaturesDisabledException exception)
        {
            _logger.LogWarning(exception, "Модели распознавания отключены настройками");

            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = exception.Message });
        }
        catch (RecognitionUnavailableException exception)
        {
            _logger.LogError(exception, "Нет доступной модели распознавания");
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "Локальная модель и облако недоступны. Повторите позже." });
        }
        catch (HttpRequestException exception)
        {
            _logger.LogError(exception, "Ollama недоступна");
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "Сервис распознавания недоступен. Проверьте настройки локальной модели." });
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return StatusCode(
                StatusCodes.Status504GatewayTimeout,
                new { error = "Модель не ответила за отведённое время." });
        }
        catch (JsonException exception)
        {
            _logger.LogWarning(exception, "Модель вернула невалидный JSON");
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "ИИ вернул невалидный формат JSON. Повторите запрос." });
        }
    }

    /// <summary>
    /// Только расшифровка речи: WAV 16 кГц, моно, 16 бит → текст.
    /// Используется кнопкой микрофона в серверном режиме (X-01 Whisper).
    /// </summary>
    [HttpPost("transcribe")]
    [RequestSizeLimit(MaxAudioBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxAudioBytes + 1024 * 1024)]
    public async Task<ActionResult> Transcribe(
        IFormFile? audio,
        CancellationToken cancellationToken)
    {
        if (audio is null || audio.Length == 0)
        {
            return BadRequest(new { error = "Нужен аудиофайл WAV 16 кГц, моно, 16 бит." });
        }

        if (audio.Length > MaxAudioBytes)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new { error = $"Аудио больше {MaxAudioBytes / 1024 / 1024} МБ." });
        }

        if (!IsAudio(audio))
        {
            return UnsupportedMediaTypeError(
                "Аудио должно быть WAV 16 кГц, моно, 16 бит.");
        }

        using var buffer = new MemoryStream();

        await using (var stream = audio.OpenReadStream())
        {
            await stream.CopyToAsync(buffer, cancellationToken);
        }

        if (!WavFormat.TryValidate(
            buffer.GetBuffer().AsSpan(0, (int)buffer.Length), out var error))
        {
            return UnsupportedMediaTypeError(error ?? "Неподдерживаемый формат аудио.");
        }

        buffer.Position = 0;

        try
        {
            var text = await _whisper.TranscribeAsync(buffer, cancellationToken);

            return Ok(new { text });
        }
        catch (WhisperUnavailableException exception)
        {
            _logger.LogError(exception, "Сервер распознавания речи не настроен");

            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = exception.Message });
        }
        catch (HttpRequestException exception)
        {
            _logger.LogError(exception, "Сервер распознавания речи недоступен");

            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "Сервер распознавания речи недоступен. Повторите позже." });
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return StatusCode(
                StatusCodes.Status504GatewayTimeout,
                new { error = "Сервер распознавания речи не ответил за отведённое время." });
        }
    }

    /// <summary>
    /// Асинхронный разбор: ставит задачу в очередь и сразу возвращает JobId.
    /// Результат придёт по SignalR (<c>/hubs/parsing</c>, событие <c>parsingResult</c>)
    /// в соединение, переданное в <paramref name="connectionId"/>.
    /// Аудиоканал в асинхронном режиме не поддерживается — передавайте фото и/или текст.
    /// </summary>
    [HttpPost("parse-async")]
    [RequestSizeLimit(MaxImageBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxImageBytes + 1024 * 1024)]
    public async Task<ActionResult> ParseInvoiceAsync(
        IFormFile? image,
        [FromForm] string? text,
        [FromForm] string? connectionId,
        [FromServices] ParsingJobQueue queue,
        CancellationToken cancellationToken)
    {
        if ((image is null || image.Length == 0) && string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "Нужен файл фото или текст приёмщика." });
        }

        if (image is { Length: > 0 } && image.Length > MaxImageBytes)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new { error = $"Фото больше {MaxImageBytes / 1024 / 1024} МБ." });
        }

        if (image is { Length: > 0 } && !IsImage(image))
        {
            return UnsupportedMediaTypeError("Фото должно быть изображением (JPEG, PNG, WebP).");
        }

        var comment = text?.Trim();

        if (comment is { Length: > MaxTextLength })
        {
            return BadRequest(new { error = $"Текст длиннее {MaxTextLength} символов." });
        }

        byte[]? imageBytes = null;

        if (image is { Length: > 0 })
        {
            using var buffer = new MemoryStream();
            await image.CopyToAsync(buffer, cancellationToken);
            imageBytes = buffer.ToArray();
        }

        var job = new ParsingJob(
            Guid.NewGuid(), imageBytes, comment ?? string.Empty, connectionId?.Trim());

        await queue.EnqueueAsync(job, cancellationToken);

        _logger.LogInformation(
            "Разбор поставлен в очередь {JobId}, фото {HasImage}, текст {TextLength} симв.",
            job.Id, imageBytes is not null, comment?.Length ?? 0);

        return Accepted(new { jobId = job.Id });
    }

    private static ObjectResult UnsupportedMediaTypeError(string error)
    {
        return new ObjectResult(new { error })
        {
            StatusCode = StatusCodes.Status415UnsupportedMediaType,
        };
    }

    private static bool IsImage(IFormFile file)
    {
        return file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            || file.ContentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAudio(IFormFile file)
    {
        return file.ContentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
            || file.ContentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase);
    }
}

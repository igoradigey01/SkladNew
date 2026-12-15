using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SkladApi.Services;

/// <summary>Распознавание речи через внешний faster-whisper-server.</summary>
public interface IWhisperTranscriber
{
    /// <summary>Базовый адрес сервера задан в настройках.</summary>
    bool IsConfigured { get; }

    /// <summary>Базовый адрес сервера — для диагностики.</summary>
    string Endpoint { get; }

    /// <summary>Имя модели на сервере — для диагностики.</summary>
    string Model { get; }

    /// <summary>Сервер отвечает на /health (результат кэшируется).</summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);

    /// <summary>Расшифровывает WAV 16 кГц, моно, 16 бит в текст.</summary>
    Task<string> TranscribeAsync(Stream audioStream, CancellationToken cancellationToken);
}

/// <summary>
/// HTTP-клиент к OpenAI-совместимому faster-whisper-server. Модель и нативные
/// библиотеки живут в отдельном контейнере, поэтому в SkladApi нет ни
/// Whisper.net, ни <c>ggml-*.bin</c>, ни платформенных <c>.so</c>.
/// </summary>
public sealed class WhisperTranscriber : IWhisperTranscriber
{
    /// <summary>Имя именованного HttpClient из Program.cs.</summary>
    public const string HttpClientName = "whisper";

    private static readonly TimeSpan HealthCacheTtl = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(2);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly WhisperSettings _settings;
    private readonly ILogger<WhisperTranscriber> _logger;
    private readonly object _healthGate = new();

    private bool _lastAvailable;
    private DateTime _lastCheckedAt = DateTime.MinValue;

    public WhisperTranscriber(
        IHttpClientFactory httpClientFactory,
        IOptions<WhisperSettings> options,
        ILogger<WhisperTranscriber> logger)
    {
        _httpClientFactory = httpClientFactory;
        _settings = options.Value;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_settings.Endpoint);

    public string Endpoint => _settings.Endpoint;

    public string Model => _settings.Model;

    private string BaseUrl => _settings.Endpoint.TrimEnd('/');

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return false;
        }

        lock (_healthGate)
        {
            if (DateTime.UtcNow - _lastCheckedAt < HealthCacheTtl)
            {
                return _lastAvailable;
            }
        }

        var available = await ProbeAsync(cancellationToken);

        lock (_healthGate)
        {
            _lastAvailable = available;
            _lastCheckedAt = DateTime.UtcNow;
        }

        return available;
    }

    public async Task<string> TranscribeAsync(
        Stream audioStream,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new WhisperUnavailableException(
                "Серверный голосовой ввод не настроен: задайте Whisper:Endpoint " +
                "(например, http://127.0.0.1:8010).");
        }

        using var buffer = new MemoryStream();
        await audioStream.CopyToAsync(buffer, cancellationToken);

        if (buffer.Length == 0)
        {
            return string.Empty;
        }

        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(buffer.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "audio.wav");
        form.Add(new StringContent(_settings.Model), "model");
        form.Add(new StringContent("ru"), "language");
        form.Add(new StringContent("json"), "response_format");
        // VAD убирает тишину: без него Whisper «додумывает» текст на пустой записи.
        form.Add(new StringContent("true"), "vad_filter");
        form.Add(new StringContent("0"), "temperature");

        var timeout = TimeSpan.FromSeconds(Math.Clamp(_settings.TimeoutSeconds, 5, 600));

        using var timeoutSource =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        var client = _httpClientFactory.CreateClient(HttpClientName);

        try
        {
            using var response = await client.PostAsync(
                $"{BaseUrl}/v1/audio/transcriptions", form, timeoutSource.Token);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(CancellationToken.None);

                throw new HttpRequestException(
                    $"Сервер распознавания речи вернул {(int)response.StatusCode}: " +
                    Truncate(body, 500));
            }

            await using var responseStream =
                await response.Content.ReadAsStreamAsync(timeoutSource.Token);
            using var document = await JsonDocument.ParseAsync(
                responseStream, cancellationToken: timeoutSource.Token);

            var text = document.RootElement.TryGetProperty("text", out var value)
                ? value.GetString() ?? string.Empty
                : string.Empty;

            var result = text.Trim();
            _logger.LogInformation("Whisper: {Length} символов распознано", result.Length);

            return result;
        }
        catch (OperationCanceledException exception)
            when (!cancellationToken.IsCancellationRequested)
        {
            throw new TaskCanceledException(
                $"Сервер распознавания речи не ответил за {timeout.TotalSeconds:0} с.",
                exception);
        }
    }

    private async Task<bool> ProbeAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timeoutSource =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(HealthTimeout);

            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response =
                await client.GetAsync($"{BaseUrl}/health", timeoutSource.Token);

            return response.IsSuccessStatusCode;
        }
        catch (Exception exception)
            when (exception is HttpRequestException or OperationCanceledException)
        {
            _logger.LogDebug(
                exception, "Сервер распознавания речи недоступен: {Endpoint}", BaseUrl);

            return false;
        }
    }

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length] + "…";
}

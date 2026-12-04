using Microsoft.Extensions.Options;
using SkladApi.Dtos;

namespace SkladApi.Services;

/// <summary>
/// Единый снимок состояния LLM для индикатора в шапке: локальная модель,
/// облако и доступность интернета. Результат кешируется на 10 секунд, чтобы
/// опрос индикатора не дёргал Ollama и внешнюю сеть на каждый запрос.
/// </summary>
public sealed class LlmStatusService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(10);

    /// <summary>Адрес для проверки интернета, если DeepSeek:BaseUrl пуст.</summary>
    private const string FallbackInternetProbeUrl = "https://api.deepseek.com";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<OllamaSettings> _ollama;
    private readonly IOptionsMonitor<DeepSeekSettings> _deepSeek;
    private readonly ILogger<LlmStatusService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private LlmStatusDto? _cached;

    public LlmStatusService(
        IServiceScopeFactory scopeFactory,
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<OllamaSettings> ollama,
        IOptionsMonitor<DeepSeekSettings> deepSeek,
        ILogger<LlmStatusService> logger)
    {
        _scopeFactory = scopeFactory;
        _httpClientFactory = httpClientFactory;
        _ollama = ollama;
        _deepSeek = deepSeek;
        _logger = logger;
    }

    public async Task<LlmStatusDto> GetStatusAsync(
        bool force,
        CancellationToken cancellationToken)
    {
        if (!force && TryGetCached() is { } cached)
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (!force && TryGetCached() is { } fresh)
            {
                return fresh;
            }

            var status = await BuildAsync(cancellationToken);
            _cached = status;

            return status;
        }
        finally
        {
            _gate.Release();
        }
    }

    private LlmStatusDto? TryGetCached() =>
        _cached is { } cached && DateTime.UtcNow - cached.CheckedAtUtc < CacheTtl
            ? cached
            : null;

    private async Task<LlmStatusDto> BuildAsync(CancellationToken cancellationToken)
    {
        var local = _ollama.CurrentValue;
        var cloud = _deepSeek.CurrentValue;

        // Интернет проверяем всегда, даже при выключенном облаке: индикатор
        // должен показывать реальную картину, готов ли резервный канал.
        var internet = await ProbeInternetAsync(cloud.BaseUrl, cancellationToken);

        var localAvailable = local.IsConfigured
            && await ProbeLocalAsync(cancellationToken);
        var cloudAvailable = cloud.IsConfigured && internet;

        return new LlmStatusDto(
            new LlmChannelDto(local.Enabled, localAvailable, local.BaseUrl, local.Model),
            new LlmChannelDto(cloud.Enabled, cloudAvailable, cloud.BaseUrl, cloud.Model),
            internet,
            ResolveState(local.Enabled, cloud.Enabled, localAvailable, cloudAvailable, internet),
            DateTime.UtcNow);
    }

    private static string ResolveState(
        bool localEnabled,
        bool cloudEnabled,
        bool localAvailable,
        bool cloudAvailable,
        bool internet)
    {
        if (!localEnabled && !cloudEnabled)
        {
            return "disabled";
        }

        if (localAvailable)
        {
            return "local";
        }

        if (cloudAvailable)
        {
            return "cloud";
        }

        return internet ? "internet" : "offline";
    }

    private async Task<bool> ProbeLocalAsync(CancellationToken cancellationToken)
    {
        // Свежий scope на каждую проверку: зонд читает актуальный BaseUrl из админки.
        await using var scope = _scopeFactory.CreateAsyncScope();
        var probe = scope.ServiceProvider.GetRequiredService<ILocalNodeHealthProbe>();

        return await probe.IsAliveAsync(cancellationToken);
    }

    private async Task<bool> ProbeInternetAsync(
        string? baseUrl,
        CancellationToken cancellationToken)
    {
        // Если адрес облака пуст — проверяем интернет по адресу DeepSeek по умолчанию.
        var probeUrl = FallbackInternetProbeUrl;

        if (!string.IsNullOrWhiteSpace(baseUrl)
            && Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            probeUrl = baseUrl.Trim();
        }

        var client = _httpClientFactory.CreateClient("internet");

        try
        {
            // Любой HTTP-ответ (включая 401/403) означает, что сеть доступна.
            using var response = await client.GetAsync(
                $"{probeUrl.TrimEnd('/')}/models", cancellationToken);

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
            when (exception is HttpRequestException
                or TaskCanceledException
                or OperationCanceledException)
        {
            _logger.LogDebug(
                "Интернет недоступен ({BaseUrl}): {Message}", probeUrl, exception.Message);

            return false;
        }
    }
}

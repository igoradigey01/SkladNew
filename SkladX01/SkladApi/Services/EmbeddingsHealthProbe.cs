namespace SkladApi.Services;

/// <summary>
/// Зонд узла эмбеддингов (bge-m3): GET /api/tags. HttpClient настроен на 600 мс,
/// поэтому любой сбой — это «узел недоступен».
/// </summary>
public sealed class EmbeddingsHealthProbe : IEmbeddingsHealthProbe
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<EmbeddingsHealthProbe> _logger;

    public EmbeddingsHealthProbe(
        HttpClient httpClient,
        ILogger<EmbeddingsHealthProbe> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<bool> IsAliveAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _httpClient.GetAsync("/api/tags", cancellationToken);

            return response.IsSuccessStatusCode;
        }
        catch (Exception exception)
            when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            _logger.LogInformation(
                "Узел эмбеддингов не отвечает: {Message}", exception.Message);

            return false;
        }
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SkladApi.Services;

/// <summary>
/// Эмбеддинги из отдельного узла Ollama (модель bge-m3).
/// Основной путь — POST /api/embed (батч), при 404 — legacy POST /api/embeddings.
/// </summary>
public sealed class OllamaEmbeddingService : IEmbeddingService
{
    private readonly HttpClient _http;
    private readonly IOptionsMonitor<EmbeddingSettings> _settings;

    public OllamaEmbeddingService(HttpClient http, IOptionsMonitor<EmbeddingSettings> settings)
    {
        _http = http;
        _settings = settings;
    }

    public bool IsAvailable => true;

    public int Dimensions => _settings.CurrentValue.Dimensions;

    public async Task<float[]> GetEmbeddingAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        var embeddings = await GetEmbeddingsAsync([text], cancellationToken);

        return embeddings[0];
    }

    public async Task<float[][]> GetEmbeddingsAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default)
    {
        var settings = _settings.CurrentValue;
        var baseUrl = settings.BaseUrl.TrimEnd('/');

        var payload = new
        {
            model = settings.Model,
            input = texts,
        };

        using var response = await _http.PostAsJsonAsync(
            $"{baseUrl}/api/embed", payload, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return await GetLegacyEmbeddingsAsync(baseUrl, settings.Model, texts, cancellationToken);
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Ollama embeddings {(int)response.StatusCode}: {body}");
        }

        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

        if (!result.TryGetProperty("embeddings", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Ollama не вернула embeddings.");
        }

        var vectors = array.EnumerateArray()
            .Select(vector => vector.EnumerateArray().Select(value => value.GetSingle()).ToArray())
            .ToArray();

        return ValidateDimensions(vectors, settings.Dimensions);
    }

    private async Task<float[][]> GetLegacyEmbeddingsAsync(
        string baseUrl,
        string model,
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken)
    {
        var vectors = new List<float[]>(texts.Count);

        foreach (var text in texts)
        {
            using var response = await _http.PostAsJsonAsync(
                $"{baseUrl}/api/embeddings",
                new { model, prompt = text },
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException($"Ollama embeddings {(int)response.StatusCode}: {body}");
            }

            var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

            if (!result.TryGetProperty("embedding", out var array) || array.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("Ollama не вернула embedding.");
            }

            vectors.Add(array.EnumerateArray().Select(value => value.GetSingle()).ToArray());
        }

        return ValidateDimensions(vectors.ToArray(), _settings.CurrentValue.Dimensions);
    }

    private static float[][] ValidateDimensions(float[][] vectors, int expected)
    {
        foreach (var vector in vectors)
        {
            if (vector.Length != expected)
            {
                throw new InvalidOperationException(
                    $"Модель эмбеддингов вернула {vector.Length} измерений, ожидалось {expected}. " +
                    "Исправьте Embedding:Dimensions в настройках LLM.");
            }
        }

        return vectors;
    }
}

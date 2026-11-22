namespace SkladApi.Services;

/// <summary>
/// Эмбеддинги текста для семантического поиска номенклатуры (Ollama nomic-embed-text).
/// </summary>
public interface IEmbeddingService
{
    Task<float[]> GetEmbeddingAsync(string text, CancellationToken cancellationToken = default);

    Task<float[][]> GetEmbeddingsAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default);
}

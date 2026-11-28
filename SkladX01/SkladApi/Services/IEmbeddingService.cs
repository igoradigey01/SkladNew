namespace SkladApi.Services;

/// <summary>
/// Эмбеддинги текста для семантического поиска номенклатуры (Ollama nomic-embed-text).
/// </summary>
public interface IEmbeddingService
{
    /// <summary>
    /// <c>false</c>, если векторный поиск отключён (Ollama:Enabled=false):
    /// вызывающий код переключается на лексический поиск без обращения к сети.
    /// </summary>
    bool IsAvailable { get; }

    Task<float[]> GetEmbeddingAsync(string text, CancellationToken cancellationToken = default);

    Task<float[][]> GetEmbeddingsAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default);
}

namespace SkladApi.Services;

/// <summary>
/// Эмбеддинги текста для семантического поиска номенклатуры
/// (отдельный узел Ollama, модель bge-m3).
/// </summary>
public interface IEmbeddingService
{
    /// <summary>
    /// <c>false</c>, если векторный поиск отключён (Embedding:Enabled=false):
    /// вызывающий код переключается на лексический поиск без обращения к сети.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>Ожидаемая размерность вектора (Embedding:Dimensions).</summary>
    int Dimensions { get; }

    Task<float[]> GetEmbeddingAsync(string text, CancellationToken cancellationToken = default);

    Task<float[][]> GetEmbeddingsAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default);
}

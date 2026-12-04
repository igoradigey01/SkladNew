using SkladApi.Services;

namespace SkladApi.Tests;

/// <summary>Заглушка эмбеддингов для тестов: не ходит в Ollama, отдаёт 768-вектор.</summary>
internal sealed class StubEmbeddingService : IEmbeddingService
{
    public bool IsAvailable => true;

    public int Dimensions => 768;

    public Task<float[]> GetEmbeddingAsync(
        string text,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Vector());

    public Task<float[][]> GetEmbeddingsAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(texts.Select(_ => Vector()).ToArray());

    private static float[] Vector() => Enumerable.Repeat(0.1f, 768).ToArray();
}

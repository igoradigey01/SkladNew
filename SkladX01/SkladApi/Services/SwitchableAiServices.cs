using Microsoft.Extensions.Options;
using SkladApi.Dtos;

namespace SkladApi.Services;

/// <summary>Тексты для отключённой флагом <c>Ollama:Enabled=false</c> локальной модели.</summary>
public static class DisabledAiMessages
{
    public const string LocalModel =
        "Локальная модель отключена (Ollama:Enabled=false).";

    public const string Embeddings =
        "Семантический поиск отключён (Embedding:Enabled=false) — используется обычный поиск.";
}

/// <summary>
/// Фасад локального провайдера: читает <see cref="OllamaSettings"/> на каждый
/// запрос, поэтому включение/выключение из админки применяется без перезапуска.
/// </summary>
public sealed class SwitchableLocalAiProvider : ILocalAiProvider
{
    private readonly OllamaMultimodalProvider _inner;
    private readonly IOptionsMonitor<OllamaSettings> _settings;

    public SwitchableLocalAiProvider(
        OllamaMultimodalProvider inner,
        IOptionsMonitor<OllamaSettings> settings)
    {
        _inner = inner;
        _settings = settings;
    }

    public bool IsConfigured => _settings.CurrentValue.IsConfigured;

    public Task<ParsedDocumentDto> ParseAsync(
        byte[]? imageBytes,
        string text,
        CancellationToken cancellationToken) =>
        IsConfigured
            ? _inner.ParseAsync(imageBytes, text, cancellationToken)
            : throw new AiFeaturesDisabledException(DisabledAiMessages.LocalModel);
}

/// <summary>Фасад зонда Ollama: при выключенной модели сеть не трогаем.</summary>
public sealed class SwitchableLocalNodeHealthProbe : ILocalNodeHealthProbe
{
    private readonly OllamaHealthProbe _inner;
    private readonly IOptionsMonitor<OllamaSettings> _settings;

    public SwitchableLocalNodeHealthProbe(
        OllamaHealthProbe inner,
        IOptionsMonitor<OllamaSettings> settings)
    {
        _inner = inner;
        _settings = settings;
    }

    public Task<bool> IsAliveAsync(CancellationToken cancellationToken) =>
        _settings.CurrentValue.IsConfigured
            ? _inner.IsAliveAsync(cancellationToken)
            : Task.FromResult(false);
}

/// <summary>
/// Фасад эмбеддингов: <see cref="IsAvailable"/> отражает живую настройку, чтобы
/// контроллеры прозрачно уходили в лексический поиск без сетевых таймаутов.
/// Зависит только от секции <c>Embeddings</c>, а не от флага локальной генерации.
/// </summary>
public sealed class SwitchableEmbeddingService : IEmbeddingService
{
    private readonly OllamaEmbeddingService _inner;
    private readonly IOptionsMonitor<EmbeddingSettings> _settings;

    public SwitchableEmbeddingService(
        OllamaEmbeddingService inner,
        IOptionsMonitor<EmbeddingSettings> settings)
    {
        _inner = inner;
        _settings = settings;
    }

    public bool IsAvailable => _settings.CurrentValue.IsConfigured;

    public int Dimensions => _settings.CurrentValue.Dimensions;

    public Task<float[]> GetEmbeddingAsync(
        string text,
        CancellationToken cancellationToken = default) =>
        IsAvailable
            ? _inner.GetEmbeddingAsync(text, cancellationToken)
            : throw new AiFeaturesDisabledException(DisabledAiMessages.Embeddings);

    public Task<float[][]> GetEmbeddingsAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default) =>
        IsAvailable
            ? _inner.GetEmbeddingsAsync(texts, cancellationToken)
            : throw new AiFeaturesDisabledException(DisabledAiMessages.Embeddings);
}

/// <summary>Фасад зонда эмбеддингов: при Enabled=false сеть не трогаем.</summary>
public sealed class SwitchableEmbeddingsHealthProbe : IEmbeddingsHealthProbe
{
    private readonly EmbeddingsHealthProbe _inner;
    private readonly IOptionsMonitor<EmbeddingSettings> _settings;

    public SwitchableEmbeddingsHealthProbe(
        EmbeddingsHealthProbe inner,
        IOptionsMonitor<EmbeddingSettings> settings)
    {
        _inner = inner;
        _settings = settings;
    }

    public Task<bool> IsAliveAsync(CancellationToken cancellationToken) =>
        _settings.CurrentValue.IsConfigured
            ? _inner.IsAliveAsync(cancellationToken)
            : Task.FromResult(false);
}

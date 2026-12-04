namespace SkladApi.Services;

/// <summary>
/// Настройки сервиса эмбеддингов: отдельный узел Ollama с моделью bge-m3.
/// Не зависит от <see cref="OllamaSettings.Enabled"/> — генерацию можно
/// выключить, а векторный поиск оставить.
/// </summary>
public sealed class EmbeddingSettings
{
    /// <summary>
    /// Имя секции в appsettings.json: <c>Embedding</c> (единственное число) — так она
    /// уже прописана в конфигурации клиента и в docs/bge-m3-vector-search.md.
    /// </summary>
    public const string SectionName = "Embedding";

    public bool Enabled { get; set; } = true;

    public string BaseUrl { get; set; } = "http://bge-m3:11434";

    public string Model { get; set; } = "bge-m3";

    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Размерность вектора модели: bge-m3 = 1024.</summary>
    public int Dimensions { get; set; } = 1024;

    public bool IsConfigured =>
        Enabled
        && !string.IsNullOrWhiteSpace(BaseUrl)
        && !string.IsNullOrWhiteSpace(Model);

    /// <summary>Размерность в допустимом диапазоне (проверяется валидатором админки).</summary>
    public bool HasValidDimensions => Dimensions is >= 256 and <= 2000;
}

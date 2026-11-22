namespace SkladApi.Services;

/// <summary>Настройки фонового backfill эмбеддингов номенклатуры.</summary>
public sealed class EmbeddingBackfillSettings
{
    public const string SectionName = "EmbeddingBackfill";

    /// <summary>Интервал прогона, минуты (минимум 1).</summary>
    public int IntervalMinutes { get; set; } = 5;

    /// <summary>Сколько позиций считать за один запрос к Ollama.</summary>
    public int BatchSize { get; set; } = 16;
}

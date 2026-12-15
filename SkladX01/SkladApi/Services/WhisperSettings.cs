namespace SkladApi.Services;

/// <summary>Настройки внешнего сервера распознавания речи (faster-whisper-server).</summary>
public sealed class WhisperSettings
{
    public const string SectionName = "Whisper";

    /// <summary>
    /// Базовый адрес OpenAI-совместимого сервера, например http://127.0.0.1:8010.
    /// Пустое значение отключает серверный голосовой ввод (503).
    /// </summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Имя модели на сервере, например Systran/faster-whisper-small.</summary>
    public string Model { get; set; } = "Systran/faster-whisper-small";

    /// <summary>
    /// Таймаут распознавания. Холодная загрузка модели на CPU/GPU занимает
    /// десятки секунд, поэтому по умолчанию 120.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// true — приложение не стартует без заданного Endpoint. По умолчанию false:
    /// сервис поднимается, а голосовые запросы отвечают 503.
    /// </summary>
    public bool Required { get; set; }
}

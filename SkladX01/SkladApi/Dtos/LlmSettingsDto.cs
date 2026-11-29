namespace SkladApi.Dtos;

/// <summary>Эффективные настройки LLM (appsettings.json + llm-settings.json).</summary>
public sealed class LlmSettingsDto
{
    public OllamaConfigDto Local { get; init; } = new();

    public EmbeddingsConfigDto Embeddings { get; init; } = new();

    public CloudConfigDto Cloud { get; init; } = new();
}

/// <summary>Локальная модель (Ollama).</summary>
public sealed class OllamaConfigDto
{
    public bool Enabled { get; init; }

    public string BaseUrl { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public int TimeoutSeconds { get; init; }
}

/// <summary>Сервис эмбеддингов (отдельный узел Ollama, bge-m3).</summary>
public sealed class EmbeddingsConfigDto
{
    public bool Enabled { get; init; }

    public string BaseUrl { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public int TimeoutSeconds { get; init; }

    public int Dimensions { get; init; }
}

/// <summary>Облачная модель / интернет. ApiKey наружу не отдаётся — только флаг.</summary>
public sealed class CloudConfigDto
{
    public bool Enabled { get; init; }

    public string BaseUrl { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public int TimeoutSeconds { get; init; }

    public bool HasApiKey { get; init; }
}

/// <summary>Тело PUT /api/llm/settings.</summary>
public sealed class LlmSettingsUpdateDto
{
    public LlmLocalUpdateDto? Local { get; init; }

    public LlmEmbeddingsUpdateDto? Embeddings { get; init; }

    public LlmCloudUpdateDto? Cloud { get; init; }
}

public sealed class LlmLocalUpdateDto
{
    public bool Enabled { get; init; }

    public string BaseUrl { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public int TimeoutSeconds { get; init; }
}

public sealed class LlmEmbeddingsUpdateDto
{
    public bool Enabled { get; init; }

    public string BaseUrl { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public int TimeoutSeconds { get; init; }

    public int Dimensions { get; init; }
}

public sealed class LlmCloudUpdateDto
{
    public bool Enabled { get; init; }

    public string BaseUrl { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public int TimeoutSeconds { get; init; }

    /// <summary>
    /// <c>null</c> — не менять сохранённый ключ, пустая строка — очистить,
    /// иначе — записать новое значение.
    /// </summary>
    public string? ApiKey { get; init; }
}

/// <summary>Ответ GET /api/llm/status: единый снимок локальной модели и интернета.</summary>
public sealed record LlmStatusDto(
    LlmChannelDto Local,
    LlmChannelDto Cloud,
    bool Internet,
    string State,
    DateTime CheckedAtUtc);

public sealed record LlmChannelDto(
    bool Enabled,
    bool Available,
    string BaseUrl,
    string Model);

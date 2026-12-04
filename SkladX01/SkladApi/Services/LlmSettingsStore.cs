using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using SkladApi.Dtos;

namespace SkladApi.Services;

/// <summary>
/// Настройки LLM, которые админ задаёт из UI. Хранятся в <c>llm-settings.json</c>
/// в корне приложения и перекрывают <c>appsettings.json</c>. После записи
/// конфигурация перезагружается — новые значения применяются без перезапуска.
/// </summary>
public interface ILlmSettingsStore
{
    string FilePath { get; }

    LlmSettingsDto Read();

    Task SaveAsync(LlmSettingsUpdateDto update, CancellationToken cancellationToken = default);
}

public sealed class LlmSettingsStore : ILlmSettingsStore
{
    public const string FileName = "llm-settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly IConfiguration _configuration;
    private readonly IConfigurationRoot? _root;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LlmSettingsStore(IConfiguration configuration, IHostEnvironment environment)
        : this(configuration, Path.Combine(environment.ContentRootPath, FileName))
    {
    }

    public LlmSettingsStore(IConfiguration configuration, string filePath)
    {
        _configuration = configuration;
        _root = configuration as IConfigurationRoot;
        FilePath = filePath;
    }

    public string FilePath { get; }

    public LlmSettingsDto Read()
    {
        var local = _configuration
            .GetSection(OllamaSettings.SectionName)
            .Get<OllamaSettings>() ?? new OllamaSettings();
        var embeddings = _configuration
            .GetSection(EmbeddingSettings.SectionName)
            .Get<EmbeddingSettings>() ?? new EmbeddingSettings();
        var cloud = _configuration
            .GetSection(DeepSeekSettings.SectionName)
            .Get<DeepSeekSettings>() ?? new DeepSeekSettings();

        return new LlmSettingsDto
        {
            Local = new OllamaConfigDto
            {
                Enabled = local.Enabled,
                BaseUrl = local.BaseUrl ?? string.Empty,
                Model = local.Model ?? string.Empty,
                TimeoutSeconds = local.TimeoutSeconds,
            },
            Embeddings = new EmbeddingsConfigDto
            {
                Enabled = embeddings.Enabled,
                BaseUrl = embeddings.BaseUrl ?? string.Empty,
                Model = embeddings.Model ?? string.Empty,
                TimeoutSeconds = embeddings.TimeoutSeconds,
                Dimensions = embeddings.Dimensions,
            },
            Cloud = new CloudConfigDto
            {
                Enabled = cloud.Enabled,
                BaseUrl = cloud.BaseUrl ?? string.Empty,
                Model = cloud.Model ?? string.Empty,
                TimeoutSeconds = cloud.TimeoutSeconds,
                HasApiKey = !string.IsNullOrWhiteSpace(cloud.ApiKey),
            },
        };
    }

    public async Task SaveAsync(
        LlmSettingsUpdateDto update,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            var root = await ReadFileAsync(cancellationToken);

            if (update.Local is { } local)
            {
                var section = root[OllamaSettings.SectionName] as JsonObject ?? new JsonObject();
                section["Enabled"] = local.Enabled;
                section["BaseUrl"] = (local.BaseUrl ?? string.Empty).Trim();
                section["Model"] = (local.Model ?? string.Empty).Trim();
                section["TimeoutSeconds"] = local.TimeoutSeconds;
                root[OllamaSettings.SectionName] = section;
            }

            if (update.Embeddings is { } embeddings)
            {
                var section = root[EmbeddingSettings.SectionName] as JsonObject ?? new JsonObject();
                section["Enabled"] = embeddings.Enabled;
                section["BaseUrl"] = (embeddings.BaseUrl ?? string.Empty).Trim();
                section["Model"] = (embeddings.Model ?? string.Empty).Trim();
                section["TimeoutSeconds"] = embeddings.TimeoutSeconds;
                section["Dimensions"] = embeddings.Dimensions;
                root[EmbeddingSettings.SectionName] = section;
            }

            if (update.Cloud is { } cloud)
            {
                var section = root[DeepSeekSettings.SectionName] as JsonObject ?? new JsonObject();
                section["Enabled"] = cloud.Enabled;
                section["BaseUrl"] = (cloud.BaseUrl ?? string.Empty).Trim();
                section["Model"] = (cloud.Model ?? string.Empty).Trim();
                section["TimeoutSeconds"] = cloud.TimeoutSeconds;

                // ApiKey: null — не трогаем, "" — очистить, значение — записать.
                if (cloud.ApiKey is not null)
                {
                    if (cloud.ApiKey.Length == 0)
                    {
                        section.Remove("ApiKey");
                    }
                    else
                    {
                        section["ApiKey"] = cloud.ApiKey;
                    }
                }

                root[DeepSeekSettings.SectionName] = section;
            }

            await WriteFileAsync(root, cancellationToken);

            _root?.Reload();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<JsonObject> ReadFileAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(FilePath))
        {
            return new JsonObject();
        }

        await using var stream = File.OpenRead(FilePath);

        if (stream.Length == 0)
        {
            return new JsonObject();
        }

        var node = await JsonNode.ParseAsync(stream, cancellationToken: cancellationToken);

        return node as JsonObject ?? new JsonObject();
    }

    private async Task WriteFileAsync(JsonObject root, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(FilePath);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = FilePath + ".tmp";

        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, root, JsonOptions, cancellationToken);
        }

        File.Move(temp, FilePath, overwrite: true);
    }
}

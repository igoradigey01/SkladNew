using Microsoft.Extensions.Configuration;
using SkladApi.Dtos;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class LlmSettingsTests
{
    [Fact]
    public void Read_returns_effective_values_and_hides_api_key()
    {
        using var temp = new TempSettingsFile();

        var settings = temp.Store.Read();

        Assert.True(settings.Local.Enabled);
        Assert.Equal("http://10.42.0.100:11434", settings.Local.BaseUrl);
        Assert.Equal("gemma4:e4b", settings.Local.Model);
        Assert.Equal(90, settings.Local.TimeoutSeconds);
        Assert.True(settings.Embeddings.Enabled);
        Assert.Equal("http://bge-m3:11434", settings.Embeddings.BaseUrl);
        Assert.Equal("bge-m3", settings.Embeddings.Model);
        Assert.Equal(1024, settings.Embeddings.Dimensions);
        Assert.True(settings.Cloud.Enabled);
        Assert.Equal("https://api.deepseek.com", settings.Cloud.BaseUrl);
        Assert.True(settings.Cloud.HasApiKey);
    }

    [Fact]
    public async Task Save_persists_values_and_reloads_configuration()
    {
        using var temp = new TempSettingsFile();

        await temp.Store.SaveAsync(new LlmSettingsUpdateDto
        {
            Local = new LlmLocalUpdateDto
            {
                Enabled = false,
                BaseUrl = " http://localhost:11434 ",
                Model = " qwen2.5 ",
                TimeoutSeconds = 30,
            },
            Embeddings = new LlmEmbeddingsUpdateDto
            {
                Enabled = true,
                BaseUrl = " http://bge-m3:11434 ",
                Model = " bge-m3 ",
                TimeoutSeconds = 20,
                Dimensions = 1024,
            },
            Cloud = new LlmCloudUpdateDto
            {
                Enabled = false,
                BaseUrl = "https://api.deepseek.com",
                Model = "deepseek-flash",
                TimeoutSeconds = 20,
                ApiKey = null,
            },
        });

        var settings = temp.Store.Read();

        Assert.False(settings.Local.Enabled);
        Assert.Equal("http://localhost:11434", settings.Local.BaseUrl);
        Assert.Equal("qwen2.5", settings.Local.Model);
        Assert.Equal(30, settings.Local.TimeoutSeconds);
        Assert.True(settings.Embeddings.Enabled);
        Assert.Equal("http://bge-m3:11434", settings.Embeddings.BaseUrl);
        Assert.Equal("bge-m3", settings.Embeddings.Model);
        Assert.Equal(20, settings.Embeddings.TimeoutSeconds);
        Assert.Equal(1024, settings.Embeddings.Dimensions);
        Assert.False(settings.Cloud.Enabled);
        Assert.Equal(20, settings.Cloud.TimeoutSeconds);

        // ApiKey = null означает «не менять»: старый ключ остаётся.
        Assert.True(settings.Cloud.HasApiKey);
        Assert.Contains("\"ApiKey\": \"secret\"", temp.Content);
    }

    [Fact]
    public async Task Save_with_empty_api_key_clears_it()
    {
        using var temp = new TempSettingsFile();

        await temp.Store.SaveAsync(new LlmSettingsUpdateDto
        {
            Cloud = new LlmCloudUpdateDto
            {
                Enabled = true,
                BaseUrl = "https://api.deepseek.com",
                Model = "deepseek-flash",
                TimeoutSeconds = 60,
                ApiKey = string.Empty,
            },
        });

        Assert.False(temp.Store.Read().Cloud.HasApiKey);
        Assert.DoesNotContain("ApiKey", temp.Content);
    }

    [Fact]
    public async Task Save_with_new_api_key_overwrites_it()
    {
        using var temp = new TempSettingsFile();

        await temp.Store.SaveAsync(new LlmSettingsUpdateDto
        {
            Cloud = new LlmCloudUpdateDto
            {
                Enabled = true,
                BaseUrl = "https://api.deepseek.com",
                Model = "deepseek-flash",
                TimeoutSeconds = 60,
                ApiKey = "new-key",
            },
        });

        Assert.Contains("\"ApiKey\": \"new-key\"", temp.Content);
        Assert.DoesNotContain("secret", temp.Content);
    }

    [Fact]
    public void Validator_accepts_valid_settings()
    {
        var errors = LlmSettingsValidator.Validate(new LlmSettingsUpdateDto
        {
            Local = ValidLocal(),
            Embeddings = ValidEmbeddings(),
            Cloud = ValidCloud(apiKey: null),
        });

        Assert.Empty(errors);
    }

    [Fact]
    public void Validator_rejects_bad_url_timeout_and_empty_model()
    {
        var errors = LlmSettingsValidator.Validate(new LlmSettingsUpdateDto
        {
            Local = new LlmLocalUpdateDto
            {
                Enabled = true,
                BaseUrl = "10.42.0.100",
                Model = " ",
                TimeoutSeconds = 1,
            },
            Cloud = new LlmCloudUpdateDto
            {
                Enabled = true,
                BaseUrl = "ftp://api.deepseek.com",
                Model = "deepseek-flash",
                TimeoutSeconds = 1000,
                ApiKey = new string('x', 401),
            },
        });

        Assert.Contains(errors, error => error.Contains("адрес должен начинаться"));
        Assert.Contains(errors, error => error.Contains("укажите модель"));
        Assert.Contains(errors, error => error.Contains("таймаут"));
        Assert.Contains(errors, error => error.Contains("API-ключ"));
    }

    [Fact]
    public void Validator_rejects_bad_embeddings_block()
    {
        var errors = LlmSettingsValidator.Validate(new LlmSettingsUpdateDto
        {
            Embeddings = new LlmEmbeddingsUpdateDto
            {
                Enabled = true,
                BaseUrl = "bge-m3:11434",
                Model = " ",
                TimeoutSeconds = 1,
                Dimensions = 8,
            },
        });

        Assert.Contains(errors, error => error.Contains("Эмбеддинги: адрес"));
        Assert.Contains(errors, error => error.Contains("Эмбеддинги: укажите модель"));
        Assert.Contains(errors, error => error.Contains("Эмбеддинги: таймаут"));
        Assert.Contains(errors, error => error.Contains("размерность"));
    }

    [Fact]
    public void Validator_allows_empty_values_when_disabled()
    {
        var errors = LlmSettingsValidator.Validate(new LlmSettingsUpdateDto
        {
            Local = new LlmLocalUpdateDto
            {
                Enabled = false,
                BaseUrl = string.Empty,
                Model = string.Empty,
                TimeoutSeconds = 30,
            },
            Embeddings = new LlmEmbeddingsUpdateDto
            {
                Enabled = false,
                BaseUrl = string.Empty,
                Model = string.Empty,
                TimeoutSeconds = 30,
                Dimensions = 1024,
            },
            Cloud = new LlmCloudUpdateDto
            {
                Enabled = false,
                BaseUrl = string.Empty,
                Model = string.Empty,
                TimeoutSeconds = 30,
            },
        });

        Assert.Empty(errors);
    }

    private static LlmLocalUpdateDto ValidLocal() => new()
    {
        Enabled = true,
        BaseUrl = "http://10.42.0.100:11434",
        Model = "gemma4:e4b",
        TimeoutSeconds = 90,
    };

    private static LlmEmbeddingsUpdateDto ValidEmbeddings() => new()
    {
        Enabled = true,
        BaseUrl = "http://bge-m3:11434",
        Model = "bge-m3",
        TimeoutSeconds = 30,
        Dimensions = 1024,
    };

    private static LlmCloudUpdateDto ValidCloud(string? apiKey) => new()
    {
        Enabled = true,
        BaseUrl = "https://api.deepseek.com",
        Model = "deepseek-flash",
        TimeoutSeconds = 60,
        ApiKey = apiKey,
    };

    private sealed class TempSettingsFile : IDisposable
    {
        private const string InitialJson = """
            {
              "Ollama": {
                "Enabled": true,
                "BaseUrl": "http://10.42.0.100:11434",
                "Model": "gemma4:e4b",
                "TimeoutSeconds": 90
              },
              "Embedding": {
                "Enabled": true,
                "BaseUrl": "http://bge-m3:11434",
                "Model": "bge-m3",
                "TimeoutSeconds": 30,
                "Dimensions": 1024
              },
              "DeepSeek": {
                "Enabled": true,
                "BaseUrl": "https://api.deepseek.com",
                "Model": "deepseek-flash",
                "TimeoutSeconds": 60,
                "ApiKey": "secret"
              }
            }
            """;

        private readonly string _directory;

        public TempSettingsFile()
        {
            _directory = Path.Combine(
                Path.GetTempPath(), "sklad-llm-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);

            FilePath = Path.Combine(_directory, LlmSettingsStore.FileName);
            File.WriteAllText(FilePath, InitialJson);

            var configuration = new ConfigurationBuilder()
                .AddJsonFile(FilePath, optional: false)
                .Build();

            Store = new LlmSettingsStore(configuration, FilePath);
        }

        public string FilePath { get; }

        public ILlmSettingsStore Store { get; }

        public string Content => File.ReadAllText(FilePath);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
                // Тест уже удалил каталог.
            }
        }
    }
}

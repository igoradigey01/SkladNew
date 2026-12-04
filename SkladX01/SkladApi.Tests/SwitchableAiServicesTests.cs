using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class SwitchableAiServicesTests
{
    private static readonly OllamaSettings Disabled = new()
    {
        Enabled = false,
        BaseUrl = "http://localhost:11434",
        Model = "test",
    };

    private static readonly OllamaSettings Enabled = new()
    {
        Enabled = true,
        BaseUrl = "http://localhost:11434",
        Model = "test",
    };

    private static readonly EmbeddingSettings EmbeddingsOn = new()
    {
        Enabled = true,
        BaseUrl = "http://bge-m3:11434",
        Model = "bge-m3",
        Dimensions = 3,
    };

    private static readonly EmbeddingSettings EmbeddingsOff = new()
    {
        Enabled = false,
        BaseUrl = "http://bge-m3:11434",
        Model = "bge-m3",
        Dimensions = 3,
    };

    [Fact]
    public void Ollama_is_enabled_by_default()
    {
        var settings = new OllamaSettings();

        Assert.True(settings.Enabled);
        Assert.True(settings.IsConfigured);
    }

    [Fact]
    public void Ollama_is_not_configured_when_disabled_or_without_url()
    {
        Assert.False(new OllamaSettings { Enabled = false }.IsConfigured);
        Assert.False(new OllamaSettings { BaseUrl = "  " }.IsConfigured);
    }

    [Fact]
    public async Task Disabled_local_provider_does_not_touch_network()
    {
        var handler = new NoNetworkHandler();
        var provider = CreateLocal(handler, Disabled);
        var facade = new SwitchableLocalAiProvider(provider, TestOptions.Monitor(Disabled));

        Assert.False(facade.IsConfigured);

        var exception = await Assert.ThrowsAsync<AiFeaturesDisabledException>(
            () => facade.ParseAsync(null, "текст", default));

        Assert.Contains("Ollama:Enabled=false", exception.Message);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Enabled_local_provider_delegates_to_ollama()
    {
        var handler = new StubHandler("""{"message":{"content":"{}"}}""");
        var monitor = TestOptions.Monitor(Enabled);
        var facade = new SwitchableLocalAiProvider(CreateLocal(handler, Enabled), monitor);

        Assert.True(facade.IsConfigured);

        await facade.ParseAsync(null, "текст", default);

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Disabled_probe_reports_unavailable_without_network()
    {
        var handler = new NoNetworkHandler();
        var probe = new OllamaHealthProbe(
            new HttpClient(handler) { BaseAddress = new Uri(Disabled.BaseUrl) },
            NullLogger<OllamaHealthProbe>.Instance);
        var facade = new SwitchableLocalNodeHealthProbe(probe, TestOptions.Monitor(Disabled));

        Assert.False(await facade.IsAliveAsync(default));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Enabled_probe_checks_ollama()
    {
        var handler = new StubHandler("""{"models":[]}""");
        var probe = new OllamaHealthProbe(
            new HttpClient(handler) { BaseAddress = new Uri(Enabled.BaseUrl) },
            NullLogger<OllamaHealthProbe>.Instance);
        var facade = new SwitchableLocalNodeHealthProbe(probe, TestOptions.Monitor(Enabled));

        Assert.True(await facade.IsAliveAsync(default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Disabled_embeddings_are_not_available_and_skip_network()
    {
        var handler = new NoNetworkHandler();
        var inner = new OllamaEmbeddingService(
            new HttpClient(handler), TestOptions.Monitor(EmbeddingsOff));
        IEmbeddingService facade = new SwitchableEmbeddingService(
            inner, TestOptions.Monitor(EmbeddingsOff));

        Assert.False(facade.IsAvailable);

        await Assert.ThrowsAsync<AiFeaturesDisabledException>(
            () => facade.GetEmbeddingAsync("плёнка", default));
        await Assert.ThrowsAsync<AiFeaturesDisabledException>(
            () => facade.GetEmbeddingsAsync(["плёнка"], default));

        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Enabled_embeddings_return_vector()
    {
        var handler = new StubHandler("""{"embeddings":[[1,2,3]]}""");
        var inner = new OllamaEmbeddingService(
            new HttpClient(handler), TestOptions.Monitor(EmbeddingsOn));
        IEmbeddingService facade = new SwitchableEmbeddingService(
            inner, TestOptions.Monitor(EmbeddingsOn));

        var vector = await facade.GetEmbeddingAsync("плёнка", default);

        Assert.Equal([1f, 2f, 3f], vector);
        Assert.Equal(1, handler.Calls);
    }

    private static OllamaMultimodalProvider CreateLocal(
        HttpMessageHandler handler,
        OllamaSettings settings) =>
        new(
            TestOptions.Monitor(settings),
            new HttpClient(handler) { BaseAddress = new Uri(settings.BaseUrl) },
            NullLogger<OllamaMultimodalProvider>.Instance);

    private sealed class StubHandler(string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>Любой запрос — ошибка: при выключенной модели сеть не нужна.</summary>
    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;

            throw new InvalidOperationException($"Сеть запрещена: {request.RequestUri}");
        }
    }
}

using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SkladApi.Dtos;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class LlmStatusServiceTests
{
    private static readonly OllamaSettings LocalOn = new()
    {
        Enabled = true,
        BaseUrl = "http://10.42.0.100:11434",
        Model = "gemma4:e4b",
    };

    private static readonly OllamaSettings LocalOff = new()
    {
        Enabled = false,
        BaseUrl = "http://10.42.0.100:11434",
        Model = "gemma4:e4b",
    };

    private static readonly DeepSeekSettings CloudOn = new()
    {
        Enabled = true,
        BaseUrl = "https://api.deepseek.com",
        Model = "deepseek-flash",
        ApiKey = "test-key",
    };

    private static readonly DeepSeekSettings CloudOff = new()
    {
        Enabled = false,
        BaseUrl = "https://api.deepseek.com",
        Model = "deepseek-flash",
        ApiKey = string.Empty,
    };

    [Fact]
    public async Task Local_state_when_ollama_is_alive()
    {
        var probe = new FakeProbe(alive: true);
        var service = Create(LocalOn, CloudOn, probe, new InternetFactory(online: true));

        var status = await service.GetStatusAsync(force: false, default);

        Assert.Equal("local", status.State);
        Assert.True(status.Local.Available);
        Assert.True(status.Internet);
        Assert.True(status.Cloud.Available);
    }

    [Fact]
    public async Task Cloud_state_when_ollama_is_down_but_internet_works()
    {
        var probe = new FakeProbe(alive: false);
        var service = Create(LocalOn, CloudOn, probe, new InternetFactory(online: true));

        var status = await service.GetStatusAsync(force: false, default);

        Assert.Equal("cloud", status.State);
        Assert.False(status.Local.Available);
        Assert.True(status.Cloud.Available);
    }

    [Fact]
    public async Task Internet_state_when_cloud_is_disabled_but_network_works()
    {
        var probe = new FakeProbe(alive: false);
        var service = Create(LocalOn, CloudOff, probe, new InternetFactory(online: true));

        var status = await service.GetStatusAsync(force: false, default);

        Assert.Equal("internet", status.State);
        Assert.True(status.Internet);
        Assert.False(status.Cloud.Available);
    }

    [Fact]
    public async Task Offline_state_when_nothing_is_available()
    {
        var probe = new FakeProbe(alive: false);
        var service = Create(LocalOn, CloudOff, probe, new InternetFactory(online: false));

        var status = await service.GetStatusAsync(force: false, default);

        Assert.Equal("offline", status.State);
        Assert.False(status.Internet);
    }

    [Fact]
    public async Task Disabled_state_when_both_channels_are_off()
    {
        var probe = new FakeProbe(alive: true);
        var service = Create(LocalOff, CloudOff, probe, new InternetFactory(online: true));

        var status = await service.GetStatusAsync(force: false, default);

        Assert.Equal("disabled", status.State);
        Assert.False(status.Local.Available);
    }

    [Fact]
    public async Task Does_not_probe_ollama_when_local_model_is_disabled()
    {
        var probe = new FakeProbe(alive: true);
        var service = Create(LocalOff, CloudOn, probe, new InternetFactory(online: true));

        var status = await service.GetStatusAsync(force: false, default);

        Assert.Equal(0, probe.Calls);
        Assert.False(status.Local.Available);
        Assert.Equal("cloud", status.State);
    }

    [Fact]
    public async Task Caches_result_until_forced()
    {
        var probe = new FakeProbe(alive: true);
        var internet = new InternetFactory(online: true);
        var service = Create(LocalOn, CloudOn, probe, internet);

        await service.GetStatusAsync(force: false, default);
        await service.GetStatusAsync(force: false, default);

        Assert.Equal(1, probe.Calls);
        Assert.Equal(1, internet.Calls);

        await service.GetStatusAsync(force: true, default);

        Assert.Equal(2, probe.Calls);
        Assert.Equal(2, internet.Calls);
    }

    private static LlmStatusService Create(
        OllamaSettings local,
        DeepSeekSettings cloud,
        ILocalNodeHealthProbe probe,
        IHttpClientFactory factory)
    {
        var services = new ServiceCollection();
        services.AddSingleton(probe);

        var provider = services.BuildServiceProvider();

        return new LlmStatusService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            factory,
            TestOptions.Monitor(local),
            TestOptions.Monitor(cloud),
            NullLogger<LlmStatusService>.Instance);
    }

    private sealed class FakeProbe(bool alive) : ILocalNodeHealthProbe
    {
        public int Calls { get; private set; }

        public Task<bool> IsAliveAsync(CancellationToken cancellationToken)
        {
            Calls++;

            return Task.FromResult(alive);
        }
    }

    private sealed class InternetFactory(bool online) : IHttpClientFactory
    {
        public int Calls { get; private set; }

        public HttpClient CreateClient(string name) =>
            new(new Handler(() => Calls++, online));
    }

    private sealed class Handler(Action onCall, bool online) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            onCall();

            if (!online)
            {
                throw new HttpRequestException("сети нет");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            });
        }
    }
}

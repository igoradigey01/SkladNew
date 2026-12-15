using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using SkladApi.Controllers;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class HealthControllerTests
{
    [Fact]
    public async Task Health_reports_configured_whisper()
    {
        var controller = new HealthController(Configuration(), new StubWhisper(
            configured: true, available: true));

        var result = Assert.IsType<OkObjectResult>(
            await controller.Get(CancellationToken.None));
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Value);

        Assert.True(payload.ContainsKey("whisper"));

        var whisper = JsonSerializer.SerializeToElement(payload["whisper"]);

        Assert.True(whisper.GetProperty("configured").GetBoolean());
        Assert.True(whisper.GetProperty("available").GetBoolean());
        Assert.Equal("test-model", whisper.GetProperty("model").GetString());
        Assert.Equal("http://whisper.test", whisper.GetProperty("endpoint").GetString());
    }

    [Fact]
    public async Task Health_reports_unconfigured_whisper()
    {
        var controller = new HealthController(Configuration(), new StubWhisper(
            configured: false, available: false));

        var result = Assert.IsType<OkObjectResult>(
            await controller.Get(CancellationToken.None));
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Value);

        var whisper = JsonSerializer.SerializeToElement(payload["whisper"]);

        Assert.False(whisper.GetProperty("configured").GetBoolean());
        Assert.False(whisper.GetProperty("available").GetBoolean());
        Assert.Equal(string.Empty, whisper.GetProperty("endpoint").GetString());
    }

    private static IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:SkladDb"] = string.Empty,
            })
            .Build();

    private sealed class StubWhisper(bool configured, bool available) : IWhisperTranscriber
    {
        public bool IsConfigured => configured;

        public string Endpoint => configured ? "http://whisper.test" : string.Empty;

        public string Model => "test-model";

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) =>
            Task.FromResult(configured && available);

        public Task<string> TranscribeAsync(
            Stream audioStream,
            CancellationToken cancellationToken) =>
            Task.FromResult(string.Empty);
    }
}

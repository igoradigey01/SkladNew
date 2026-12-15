using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class WhisperTranscriberTests
{
    [Fact]
    public async Task TranscribeAsync_sends_openai_multipart_and_returns_text()
    {
        var handler = new RecordingHandler(_ => Json(
            HttpStatusCode.OK, """{"text":"  шайба сто штук "}"""));
        var transcriber = Create(handler, "http://whisper.test");

        using var audio = new MemoryStream(WavFormat.BuildSilence(1600));

        var text = await transcriber.TranscribeAsync(audio, CancellationToken.None);

        Assert.Equal("шайба сто штук", text);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal(
            "http://whisper.test/v1/audio/transcriptions",
            handler.RequestUri);
        Assert.Contains("name=file", handler.Body);
        Assert.Contains("audio.wav", handler.Body);
        Assert.Contains("name=model", handler.Body);
        Assert.Contains("Systran/faster-whisper-small", handler.Body);
        Assert.Contains("name=language", handler.Body);
        Assert.Contains("name=vad_filter", handler.Body);
        Assert.Contains("name=temperature", handler.Body);
    }

    [Fact]
    public async Task TranscribeAsync_returns_empty_for_empty_stream()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, """{"text":""}"""));
        var transcriber = Create(handler, "http://whisper.test");

        using var audio = new MemoryStream();

        var text = await transcriber.TranscribeAsync(audio, CancellationToken.None);

        Assert.Equal(string.Empty, text);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task TranscribeAsync_throws_when_endpoint_is_not_configured()
    {
        var transcriber = Create(
            new RecordingHandler(_ => Json(HttpStatusCode.OK, """{"text":""}""")),
            endpoint: string.Empty);

        using var audio = new MemoryStream(WavFormat.BuildSilence(1600));

        var exception = await Assert.ThrowsAsync<WhisperUnavailableException>(
            () => transcriber.TranscribeAsync(audio, CancellationToken.None));

        Assert.Contains("Whisper:Endpoint", exception.Message);
    }

    [Fact]
    public async Task TranscribeAsync_maps_http_error_to_HttpRequestException()
    {
        var handler = new RecordingHandler(_ => Json(
            HttpStatusCode.InternalServerError, """{"detail":"model failed"}"""));
        var transcriber = Create(handler, "http://whisper.test");

        using var audio = new MemoryStream(WavFormat.BuildSilence(1600));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => transcriber.TranscribeAsync(audio, CancellationToken.None));

        Assert.Contains("500", exception.Message);
        Assert.Contains("model failed", exception.Message);
    }

    [Fact]
    public async Task TranscribeAsync_wraps_cancellation_as_timeout()
    {
        var handler = new ThrowingHandler(new TaskCanceledException("timeout"));
        var transcriber = Create(handler, "http://whisper.test");

        using var audio = new MemoryStream(WavFormat.BuildSilence(1600));

        var exception = await Assert.ThrowsAsync<TaskCanceledException>(
            () => transcriber.TranscribeAsync(audio, CancellationToken.None));

        Assert.Contains("не ответил", exception.Message);
    }

    [Fact]
    public async Task IsAvailableAsync_returns_false_when_not_configured()
    {
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var transcriber = Create(handler, endpoint: string.Empty);

        Assert.False(await transcriber.IsAvailableAsync(CancellationToken.None));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task IsAvailableAsync_probes_health_endpoint()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var transcriber = Create(handler, "http://whisper.test");

        Assert.True(await transcriber.IsAvailableAsync(CancellationToken.None));
        Assert.Equal("http://whisper.test/health", handler.RequestUri);
        Assert.Equal(HttpMethod.Get, handler.Method);
    }

    [Fact]
    public async Task IsAvailableAsync_caches_result()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var transcriber = Create(handler, "http://whisper.test");

        Assert.True(await transcriber.IsAvailableAsync(CancellationToken.None));
        Assert.True(await transcriber.IsAvailableAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task IsAvailableAsync_returns_false_on_connection_error()
    {
        var handler = new ThrowingHandler(new HttpRequestException("connection refused"));
        var transcriber = Create(handler, "http://whisper.test");

        Assert.False(await transcriber.IsAvailableAsync(CancellationToken.None));
    }

    private static WhisperTranscriber Create(
        HttpMessageHandler handler,
        string endpoint)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var factory = new StubHttpClientFactory(client);
        var settings = Options.Create(new WhisperSettings
        {
            Endpoint = endpoint,
            Model = "Systran/faster-whisper-small",
            TimeoutSeconds = 5,
        });

        return new WhisperTranscriber(
            factory,
            settings,
            NullLogger<WhisperTranscriber>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public string? RequestUri { get; private set; }

        public HttpMethod? Method { get; private set; }

        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            RequestUri = request.RequestUri?.ToString();
            Method = request.Method;

            if (request.Content is not null)
            {
                Body = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return response(request);
        }
    }

    private sealed class ThrowingHandler(Exception exception) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(exception);
    }
}

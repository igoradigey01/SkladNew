using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class RecognitionTranscribeEndpointTests
{
    [Fact]
    public async Task Transcribe_returns_text()
    {
        var controller = Create(new StubWhisper(
            (_, _) => Task.FromResult("шайба сто штук")));

        var result = await controller.Transcribe(
            AudioFile(WavFormat.BuildSilence(1600)), CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal("шайба сто штук", ReadText(ok.Value));
    }

    [Fact]
    public async Task Transcribe_rejects_missing_audio()
    {
        var controller = Create(new StubWhisper((_, _) => Task.FromResult("")));

        var result = await controller.Transcribe(null, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Transcribe_rejects_empty_audio()
    {
        var controller = Create(new StubWhisper((_, _) => Task.FromResult("")));

        var result = await controller.Transcribe(
            AudioFile([]), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Transcribe_rejects_webm()
    {
        var controller = Create(new StubWhisper((_, _) => Task.FromResult("")));

        var webm = new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x01, 0, 0, 0, 0, 0, 0, 0 };

        var result = await controller.Transcribe(
            AudioFile(webm, "audio.webm", "audio/webm"), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, objectResult.StatusCode);
    }

    [Fact]
    public async Task Transcribe_returns_503_when_whisper_is_not_configured()
    {
        var controller = Create(new StubWhisper(
            (_, _) => throw new WhisperUnavailableException("нет сервера")));

        var result = await controller.Transcribe(
            AudioFile(WavFormat.BuildSilence(1600)), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);
    }

    [Fact]
    public async Task Transcribe_returns_502_when_whisper_is_unreachable()
    {
        var controller = Create(new StubWhisper(
            (_, _) => throw new HttpRequestException("нет связи")));

        var result = await controller.Transcribe(
            AudioFile(WavFormat.BuildSilence(1600)), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status502BadGateway, objectResult.StatusCode);
    }

    [Fact]
    public async Task Transcribe_returns_504_on_timeout()
    {
        var controller = Create(new StubWhisper(
            (_, _) => throw new TaskCanceledException("timeout")));

        var result = await controller.Transcribe(
            AudioFile(WavFormat.BuildSilence(1600)), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status504GatewayTimeout, objectResult.StatusCode);
    }

    private static RecognitionController Create(IWhisperTranscriber whisper) =>
        new(
            new StubRecognitionService(),
            whisper,
            NullLogger<RecognitionController>.Instance);

    private static IFormFile AudioFile(
        byte[] bytes,
        string fileName = "audio.wav",
        string contentType = "audio/wav")
    {
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "audio", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
    }

    private static string? ReadText(object? value) =>
        value is null
            ? null
            : JsonSerializer.SerializeToElement(value).GetProperty("text").GetString();

    private sealed class StubWhisper(
        Func<Stream, CancellationToken, Task<string>> transcribe) : IWhisperTranscriber
    {
        public bool IsConfigured => true;

        public string Endpoint => "http://whisper.test";

        public string Model => "test";

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<string> TranscribeAsync(
            Stream audioStream,
            CancellationToken cancellationToken) =>
            transcribe(audioStream, cancellationToken);
    }

    private sealed class StubRecognitionService : IMultimodalRecognitionService
    {
        public Task<ParsedDocumentDto> RecognizeInvoiceAsync(
            Stream? imageStream,
            Stream? audioStream,
            string? text,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ParsedDocumentDto());
    }
}

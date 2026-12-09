using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class MediaStorageTests
{
    [Fact]
    public async Task SaveAsync_writes_png_and_returns_metadata()
    {
        using var temp = new TempStorage();
        var file = PngFile("front.png");

        var info = await temp.Storage.SaveAsync(
            file,
            productId: 7,
            scope: "products",
            CancellationToken.None);

        Assert.StartsWith("products/7/", info.RelativePath);
        Assert.EndsWith(".png", info.RelativePath);
        Assert.Equal("image/png", info.ContentType);
        Assert.Equal("front.png", info.OriginalName);
        Assert.True(File.Exists(temp.Resolve(info.RelativePath)));
    }

    [Fact]
    public async Task SaveAsync_rejects_gif()
    {
        using var temp = new TempStorage();
        byte[] gif = "GIF89a"u8.ToArray();
        var file = new FormFile(new MemoryStream(gif), 0, gif.Length, "files", "x.gif");

        var exception = await Assert.ThrowsAsync<MediaValidationException>(
            () => temp.Storage.SaveAsync(file, 1, "products", CancellationToken.None));

        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, exception.StatusCode);
    }

    [Fact]
    public void ResolvePhysicalPath_rejects_traversal()
    {
        using var temp = new TempStorage();

        Assert.Throws<InvalidOperationException>(
            () => temp.Storage.ResolvePhysicalPath("../secret.txt"));
    }

    [Fact]
    public async Task Delete_removes_saved_file()
    {
        using var temp = new TempStorage();
        var info = await temp.Storage.SaveAsync(
            PngFile("front.png"),
            productId: 7,
            scope: "products",
            CancellationToken.None);

        temp.Storage.Delete(info.RelativePath);

        Assert.False(File.Exists(temp.Resolve(info.RelativePath)));
    }

    private static IFormFile PngFile(string name)
    {
        byte[] png =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        ];

        return new FormFile(new MemoryStream(png), 0, png.Length, "files", name);
    }

    private sealed class TempStorage : IDisposable
    {
        private readonly string _root;

        public TempStorage()
        {
            _root = Path.Combine(
                Path.GetTempPath(),
                "sklad-media-storage-tests",
                Guid.NewGuid().ToString("N"));

            var environment = new TestEnvironment { ContentRootPath = _root };
            var options = Options.Create(new MediaSettings
            {
                StoragePath = _root,
                MaxFileBytes = 8 * 1024 * 1024,
                MaxPhotosPerProduct = 10,
            });

            Storage = new MediaStorage(
                options,
                environment,
                NullLogger<MediaStorage>.Instance);
        }

        public MediaStorage Storage { get; }

        public string Resolve(string relativePath) => Storage.ResolvePhysicalPath(relativePath);

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "SkladApi.Tests";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}

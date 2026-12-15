using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;
using SkladDB.Services;
using Xunit;

namespace SkladApi.Tests;

public class StorefrontEndpointTests
{
    [Fact]
    public async Task Upsert_creates_overlay_and_generates_slug()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = CreateController(context, temp);

        var result = await controller.Upsert(
            id,
            new ОбновитьВитринуDto
            {
                Опубликован = true,
                НазваниеВитрины = "Шкаф витринный",
                КраткоеОписание = "Коротко",
                ПолноеОписание = "Полное описание",
                MetaTitle = "SEO",
                SeoОписание = "SEO описание",
                Порядок = 5,
            },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var overlay = await context.ТоварыВитрины.SingleAsync();
        Assert.True(overlay.Опубликован);
        Assert.Equal("Шкаф витринный", overlay.НазваниеВитрины);
        Assert.Equal("shkaf-vitrinnyy", overlay.Slug);
        Assert.Equal("Коротко", overlay.КраткоеОписание);
        Assert.Equal(5, overlay.Порядок);
    }

    [Fact]
    public async Task Upsert_rejects_duplicate_slug()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var first = await SeedNomenclatureAsync(context, "НМ-1", "Первый");
        var second = await SeedNomenclatureAsync(context, "НМ-2", "Второй");
        var controller = CreateController(context, temp);

        await controller.Upsert(
            first,
            new ОбновитьВитринуDto { Опубликован = true, Slug = "shared" },
            CancellationToken.None);

        var result = await controller.Upsert(
            second,
            new ОбновитьВитринуDto { Опубликован = true, Slug = "shared" },
            CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Contains("suggestedSlug", conflict.Value!.ToString());
    }

    [Fact]
    public async Task Upsert_replaces_attributes()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = CreateController(context, temp);

        await controller.Upsert(
            id,
            new ОбновитьВитринуDto
            {
                Атрибуты =
                [
                    new ВитринныйАтрибутDto { Название = "Цвет", Значение = "Белый", Порядок = 0 },
                    new ВитринныйАтрибутDto { Название = "Материал", Значение = "ЛДСП", Порядок = 1 },
                ],
            },
            CancellationToken.None);

        Assert.Equal(2, await context.ЗначенияВитринныхАтрибутов.CountAsync());
        Assert.Equal(2, await context.ВитринныеАтрибуты.CountAsync());

        await controller.Upsert(
            id,
            new ОбновитьВитринуDto
            {
                Атрибуты =
                [
                    new ВитринныйАтрибутDto { Название = "Цвет", Значение = "Серый", Порядок = 0 },
                ],
            },
            CancellationToken.None);

        var value = await context.ЗначенияВитринныхАтрибутов
            .Include(item => item.Атрибут)
            .SingleAsync();
        Assert.Equal("Цвет", value.Атрибут!.Название);
        Assert.Equal("Серый", value.Значение);
    }

    [Fact]
    public async Task AddPhotos_saves_file_and_metadata()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = CreateController(context, temp);

        var result = await controller.AddPhotos(
            id,
            [PngFile("front.png")],
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var photo = await context.ФотоВитрины.SingleAsync();
        Assert.True(photo.ЭтоГлавное);
        Assert.StartsWith($"products/{id}/", photo.ОтносительныйПуть);
        Assert.Equal("image/png", photo.ContentType);
        Assert.True(File.Exists(temp.Resolve(photo.ОтносительныйПуть)));
    }

    [Fact]
    public async Task DeletePhoto_removes_row_and_file()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = CreateController(context, temp);

        await controller.AddPhotos(id, [PngFile("front.png")], CancellationToken.None);
        var photo = await context.ФотоВитрины.SingleAsync();
        var path = temp.Resolve(photo.ОтносительныйПуть);

        var result = await controller.DeletePhoto(photo.Id, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.Empty(context.ФотоВитрины);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Get_returns_overlay_photos_and_attributes()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = CreateController(context, temp);

        await controller.Upsert(
            id,
            new ОбновитьВитринуDto
            {
                Опубликован = true,
                Атрибуты =
                [
                    new ВитринныйАтрибутDto { Название = "Цвет", Значение = "Белый" },
                ],
            },
            CancellationToken.None);
        await controller.AddPhotos(id, [PngFile("front.png")], CancellationToken.None);

        var result = await controller.Get(id, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<ВитринаТоварDto>(ok.Value);

        Assert.True(dto.Опубликован);
        Assert.Single(dto.Фотографии);
        Assert.Single(dto.Атрибуты);
        Assert.Equal("Белый", dto.Атрибуты[0].Значение);
    }

    [Fact]
    public async Task Upsert_rejects_too_long_seo()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = CreateController(context, temp);

        var result = await controller.Upsert(
            id,
            new ОбновитьВитринуDto { SeoОписание = new string('x', 1001) },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Get_returns_not_found_for_unknown_nomenclature()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var result = await controller.Get(9999, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    private static ВитринаController CreateController(
        SkladContext context,
        TempMedia temp) =>
        new(context, temp.Storage);

    private static SkladContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<SkladContext>()
            .UseInMemoryDatabase($"storefront-{Guid.NewGuid()}")
            .Options;

        return new SkladContext(options, new FakeCurrentUserService());
    }

    private static async Task<int> SeedNomenclatureAsync(
        SkladContext context,
        string code = "НМ-STORE-1",
        string name = "Шкаф витринный")
    {
        var entity = new Номенклатура
        {
            Код = code,
            Название = name,
            ТипId = 1,
            БазоваяЕдИзмId = 1,
            Активен = true,
            ПоказыватьВМагазине = true,
        };

        context.Номенклатуры.Add(entity);
        await context.SaveChangesAsync();

        return entity.Id;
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

    private sealed class TempMedia : IDisposable
    {
        private readonly string _root;

        public TempMedia()
        {
            _root = Path.Combine(
                Path.GetTempPath(),
                "sklad-media-tests",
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

    private sealed class FakeCurrentUserService : ICurrentUserService
    {
        public string? UserId => null;
    }
}

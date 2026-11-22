using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladDB.Data;
using SkladDB.Models;
using SkladDB.Services;
using Xunit;

namespace SkladApi.Tests;

public class StorefrontEndpointTests
{
    [Fact]
    public async Task Upsert_creates_and_returns_overlay()
    {
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = new ВитринаController(context);

        var put = await controller.Upsert(
            id,
            new ОбновитьВитринуDto { SeoОписание = "SEO текст", Наценка = 15m, Порядок = 5 },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(put);

        var dto = await GetOverlayAsync(controller, id);
        Assert.Equal("SEO текст", dto.SeoОписание);
        Assert.Equal(15m, dto.Наценка);
        Assert.Equal(5, dto.Порядок);
    }

    [Fact]
    public async Task Upsert_updates_existing_overlay()
    {
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = new ВитринаController(context);

        await controller.Upsert(
            id,
            new ОбновитьВитринуDto { SeoОписание = "старое", Порядок = 1 },
            CancellationToken.None);
        await controller.Upsert(
            id,
            new ОбновитьВитринуDto { SeoОписание = "новое", Порядок = 9 },
            CancellationToken.None);

        var dto = await GetOverlayAsync(controller, id);
        Assert.Equal("новое", dto.SeoОписание);
        Assert.Equal(9, dto.Порядок);
        Assert.Single(context.ТоварыВитрины);
    }

    [Fact]
    public async Task Upsert_returns_not_found_for_unknown_nomenclature()
    {
        await using var context = CreateContext();
        var controller = new ВитринаController(context);

        var result = await controller.Upsert(
            9999,
            new ОбновитьВитринуDto { Порядок = 1 },
            CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task Upsert_rejects_too_long_seo()
    {
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = new ВитринаController(context);

        var result = await controller.Upsert(
            id,
            new ОбновитьВитринуDto { SeoОписание = new string('x', 1001) },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task AddPhoto_stores_bytes_and_lists_photo()
    {
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = new ВитринаController(context);

        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
        var file = new FormFile(new MemoryStream(png), 0, png.Length, "file", "p.png");

        var created = await controller.AddPhoto(id, file, null, CancellationToken.None);

        Assert.IsType<CreatedResult>(created);

        var dto = await GetOverlayAsync(controller, id);
        var photo = Assert.Single(dto.Фотографии);
        Assert.Equal(0, photo.Порядок);
        Assert.Equal($"/api/shop/photos/{photo.Id}", photo.Url);

        var stored = await context.ФотоВитрины.SingleAsync();
        Assert.Equal(png, stored.Данные);
    }

    [Fact]
    public async Task AddPhoto_rejects_empty_file()
    {
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = new ВитринаController(context);

        var result = await controller.AddPhoto(id, null, null, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task DeletePhoto_removes_and_returns_404_for_missing()
    {
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = new ВитринаController(context);

        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00 };
        var file = new FormFile(new MemoryStream(png), 0, png.Length, "file", "p.png");
        await controller.AddPhoto(id, file, null, CancellationToken.None);

        var photoId = (await context.ФотоВитрины.SingleAsync()).Id;

        var deleted = await controller.DeletePhoto(photoId, CancellationToken.None);
        Assert.IsType<NoContentResult>(deleted);
        Assert.Empty(context.ФотоВитрины);

        var again = await controller.DeletePhoto(photoId, CancellationToken.None);
        Assert.IsType<NotFoundResult>(again);
    }

    [Fact]
    public async Task Get_returns_empty_overlay_for_existing_nomenclature()
    {
        await using var context = CreateContext();
        var id = await SeedNomenclatureAsync(context);
        var controller = new ВитринаController(context);

        var dto = await GetOverlayAsync(controller, id);

        Assert.Null(dto.SeoОписание);
        Assert.Null(dto.Наценка);
        Assert.Equal(0, dto.Порядок);
        Assert.Empty(dto.Фотографии);
    }

    [Fact]
    public async Task Get_returns_not_found_for_unknown_nomenclature()
    {
        await using var context = CreateContext();
        var controller = new ВитринаController(context);

        var result = await controller.Get(9999, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    private static SkladContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<SkladContext>()
            .UseInMemoryDatabase($"storefront-{Guid.NewGuid()}")
            .Options;

        return new SkladContext(options, new FakeCurrentUserService());
    }

    private static async Task<int> SeedNomenclatureAsync(SkladContext context)
    {
        var entity = new Номенклатура
        {
            Код = "НМ-STORE-1",
            Название = "Шкаф витринный",
            ТипId = 1,
            БазоваяЕдИзмId = 1,
            Активен = true,
            ПоказыватьВМагазине = true,
        };

        context.Номенклатуры.Add(entity);
        await context.SaveChangesAsync();

        return entity.Id;
    }

    private static async Task<ВитринаТоварDto> GetOverlayAsync(
        ВитринаController controller,
        int id)
    {
        var result = await controller.Get(id, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result.Result);

        return Assert.IsType<ВитринаТоварDto>(ok.Value);
    }

    private sealed class FakeCurrentUserService : ICurrentUserService
    {
        public string? UserId => null;
    }
}

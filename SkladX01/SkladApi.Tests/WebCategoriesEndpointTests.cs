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

public class WebCategoriesEndpointTests
{
    [Fact]
    public async Task Create_generates_slug_and_nests_child()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var rootResult = await controller.Create(
            new ИзменитьКатегориюСайтаDto { Название = "Мебель" },
            CancellationToken.None);

        var root = Assert.IsType<КатегорияСайтаDto>(
            Assert.IsType<CreatedResult>(rootResult).Value);

        Assert.Equal("mebel", root.Slug);
        Assert.Equal(0, root.Уровень);

        var childResult = await controller.Create(
            new ИзменитьКатегориюСайтаDto
            {
                Название = "Шкафы",
                РодительId = root.Id,
            },
            CancellationToken.None);

        var child = Assert.IsType<КатегорияСайтаDto>(
            Assert.IsType<CreatedResult>(childResult).Value);

        Assert.Equal(1, child.Уровень);
        Assert.Equal(root.Id, child.РодительId);

        var list = Assert.IsType<OkObjectResult>(
            (await controller.GetAll(CancellationToken.None)).Result);
        var items = Assert.IsAssignableFrom<IReadOnlyList<КатегорияСайтаDto>>(list.Value);

        Assert.Equal(new[] { root.Id, child.Id }, items.Select(item => item.Id));
    }

    [Fact]
    public async Task Create_rejects_group_used_by_another_category()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var group = await SeedGroupAsync(context);
        var controller = CreateController(context, temp);

        await controller.Create(
            new ИзменитьКатегориюСайтаDto
            {
                Название = "Мебель",
                СкладскаяГруппаId = group.Id,
            },
            CancellationToken.None);

        var result = await controller.Create(
            new ИзменитьКатегориюСайтаDto
            {
                Название = "Ещё мебель",
                СкладскаяГруппаId = group.Id,
            },
            CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, status.StatusCode);
    }

    [Fact]
    public async Task Update_rejects_parent_cycle()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var root = await CreateCategoryAsync(controller, "Мебель");
        var child = await CreateCategoryAsync(controller, "Шкафы", root.Id);

        var result = await controller.Update(
            root.Id,
            new ИзменитьКатегориюСайтаDto
            {
                Название = "Мебель",
                РодительId = child.Id,
            },
            CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, status.StatusCode);
    }

    [Fact]
    public async Task Delete_rejects_category_with_children()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var root = await CreateCategoryAsync(controller, "Мебель");
        await CreateCategoryAsync(controller, "Шкафы", root.Id);

        var result = await controller.Delete(root.Id, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task Delete_rejects_category_with_explicit_products()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var category = await CreateCategoryAsync(controller, "Мебель");
        var nomenclatureId = await SeedNomenclatureAsync(context);
        context.ТоварыВитрины.Add(new ТоварВитрины
        {
            НоменклатураId = nomenclatureId,
            Опубликован = true,
            КатегорияСайтаId = category.Id,
        });
        await context.SaveChangesAsync();

        var result = await controller.Delete(category.Id, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task Delete_rejects_category_with_auto_products()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var group = await SeedGroupAsync(context);
        var controller = CreateController(context, temp);

        var category = await CreateCategoryAsync(
            controller,
            "Мебель",
            groupId: group.Id);

        var nomenclatureId = await SeedNomenclatureAsync(context, group.Id);
        context.ТоварыВитрины.Add(new ТоварВитрины
        {
            НоменклатураId = nomenclatureId,
            Опубликован = true,
        });
        await context.SaveChangesAsync();

        var result = await controller.Delete(category.Id, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task Move_swaps_siblings()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var first = await CreateCategoryAsync(controller, "Мебель");
        var second = await CreateCategoryAsync(controller, "Свет");

        var result = await controller.Move(
            second.Id,
            new ПереместитьКатегориюDto { Направление = "вверх" },
            CancellationToken.None);

        Assert.IsType<NoContentResult>(result);

        var list = Assert.IsType<OkObjectResult>(
            (await controller.GetAll(CancellationToken.None)).Result);
        var items = Assert.IsAssignableFrom<IReadOnlyList<КатегорияСайтаDto>>(list.Value);

        Assert.Equal(new[] { second.Id, first.Id }, items.Select(item => item.Id));
    }

    [Fact]
    public async Task Visibility_can_be_toggled()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var category = await CreateCategoryAsync(controller, "Мебель");

        var result = await controller.SetVisibility(
            category.Id,
            new ИзменитьВидимостьКатегорииDto { Показывать = false },
            CancellationToken.None);

        Assert.IsType<NoContentResult>(result);

        var list = Assert.IsType<OkObjectResult>(
            (await controller.GetAll(CancellationToken.None)).Result);
        var item = Assert.Single(
            Assert.IsAssignableFrom<IReadOnlyList<КатегорияСайтаDto>>(list.Value));

        Assert.False(item.Показывать);
    }

    [Fact]
    public async Task Image_upload_and_delete_roundtrip()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var controller = CreateController(context, temp);

        var category = await CreateCategoryAsync(controller, "Мебель");

        var upload = await controller.UploadImage(
            category.Id,
            PngFile("cover.png"),
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(upload);

        var withImage = Assert.IsType<КатегорияСайтаDto>(
            Assert.IsType<OkObjectResult>(
                (await controller.GetById(category.Id, CancellationToken.None)).Result).Value);

        Assert.False(string.IsNullOrWhiteSpace(withImage.ОбложкаУрл));

        var delete = await controller.DeleteImage(category.Id, CancellationToken.None);

        Assert.IsType<NoContentResult>(delete);

        var withoutImage = Assert.IsType<КатегорияСайтаDto>(
            Assert.IsType<OkObjectResult>(
                (await controller.GetById(category.Id, CancellationToken.None)).Result).Value);

        Assert.Null(withoutImage.ОбложкаУрл);
    }

    [Fact]
    public async Task Upsert_exposes_explicit_and_auto_categories()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var group = await SeedGroupAsync(context);
        var categoryController = CreateController(context, temp);

        var auto = await CreateCategoryAsync(
            categoryController,
            "Мебель по группе",
            groupId: group.Id);
        var explicitCategory = await CreateCategoryAsync(categoryController, "Распродажа");

        var nomenclatureId = await SeedNomenclatureAsync(context, group.Id);
        var storefront = new ВитринаController(context, temp.Storage);

        await storefront.Upsert(
            nomenclatureId,
            new ОбновитьВитринуDto
            {
                Опубликован = true,
                НазваниеВитрины = "Шкаф",
                КатегорияСайтаId = explicitCategory.Id,
            },
            CancellationToken.None);

        var explicitDto = Assert.IsType<ВитринаТоварDto>(
            Assert.IsType<OkObjectResult>(
                (await storefront.Get(nomenclatureId, CancellationToken.None)).Result).Value);

        Assert.Equal(explicitCategory.Id, explicitDto.КатегорияСайтаId);
        Assert.Equal(auto.Id, explicitDto.АвтоКатегорияId);
        Assert.Equal(auto.Название, explicitDto.АвтоКатегорияНазвание);
        Assert.Equal(explicitCategory.Название, explicitDto.ЭффективнаяКатегорияНазвание);

        await storefront.Upsert(
            nomenclatureId,
            new ОбновитьВитринуDto
            {
                Опубликован = true,
                НазваниеВитрины = "Шкаф",
                КатегорияСайтаId = null,
            },
            CancellationToken.None);

        var autoDto = Assert.IsType<ВитринаТоварDto>(
            Assert.IsType<OkObjectResult>(
                (await storefront.Get(nomenclatureId, CancellationToken.None)).Result).Value);

        Assert.Null(autoDto.КатегорияСайтаId);
        Assert.Equal(auto.Название, autoDto.ЭффективнаяКатегорияНазвание);
    }

    [Fact]
    public async Task Upsert_rejects_unknown_category()
    {
        using var temp = new TempMedia();
        await using var context = CreateContext();
        var nomenclatureId = await SeedNomenclatureAsync(context);
        var storefront = new ВитринаController(context, temp.Storage);

        var result = await storefront.Upsert(
            nomenclatureId,
            new ОбновитьВитринуDto
            {
                Опубликован = true,
                КатегорияСайтаId = 9999,
            },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    private static КатегорииСайтаController CreateController(
        SkladContext context,
        TempMedia temp) =>
        new(context, temp.Storage);

    private static async Task<КатегорияСайтаDto> CreateCategoryAsync(
        КатегорииСайтаController controller,
        string name,
        int? parentId = null,
        int? groupId = null)
    {
        var result = await controller.Create(
            new ИзменитьКатегориюСайтаDto
            {
                Название = name,
                РодительId = parentId,
                СкладскаяГруппаId = groupId,
            },
            CancellationToken.None);

        return Assert.IsType<КатегорияСайтаDto>(
            Assert.IsType<CreatedResult>(result).Value);
    }

    private static SkladContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<SkladContext>()
            .UseInMemoryDatabase($"web-categories-{Guid.NewGuid()}")
            .Options;

        return new SkladContext(options, new FakeCurrentUserService());
    }

    private static async Task<ГруппаНоменклатуры> SeedGroupAsync(
        SkladContext context,
        string name = "Мебель")
    {
        var group = new ГруппаНоменклатуры
        {
            Название = name,
            Активен = true,
        };

        context.ГруппыНоменклатуры.Add(group);
        await context.SaveChangesAsync();

        return group;
    }

    private static async Task<int> SeedNomenclatureAsync(
        SkladContext context,
        int? groupId = null)
    {
        var entity = new Номенклатура
        {
            Код = $"НМ-{Guid.NewGuid():N}"[..20],
            Название = "Товар",
            ТипId = 1,
            БазоваяЕдИзмId = 1,
            ГруппаId = groupId,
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

        return new FormFile(new MemoryStream(png), 0, png.Length, "file", name);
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

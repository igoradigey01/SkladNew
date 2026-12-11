using Microsoft.AspNetCore.Mvc;
using ShopApi.Dtos;
using ShopApi.Repositories;

namespace ShopApi.Controllers;

[ApiController]
[Route("api/shop/categories")]
public class ShopCategoriesController : ControllerBase
{
    private readonly IShopCatalogRepository _catalog;

    public ShopCategoriesController(IShopCatalogRepository catalog)
    {
        _catalog = catalog;
    }

    /// <summary>Публичное дерево видимых витринных категорий.</summary>
    [HttpGet]
    public async Task<ActionResult<КаталогСайтаDto>> Get(
        CancellationToken cancellationToken)
    {
        var catalog = await _catalog.GetCategoryTreeAsync(cancellationToken);

        return Ok(catalog);
    }

    /// <summary>Категория по slug или числовому id: дети и хлебные крошки.</summary>
    [HttpGet("{slugOrId}")]
    public async Task<ActionResult<СтраницаКатегорииСайтаDto>> GetOne(
        string slugOrId,
        CancellationToken cancellationToken)
    {
        var category = await _catalog.GetCategoryAsync(slugOrId, cancellationToken);

        return category is null
            ? NotFound(new { error = "Категория не найдена." })
            : Ok(category);
    }
}

using Microsoft.AspNetCore.Mvc;
using ShopApi.Dtos;
using ShopApi.Repositories;

namespace ShopApi.Controllers;

[ApiController]
[Route("api/shop/products")]
public class ShopProductsController : ControllerBase
{
    private readonly IShopCatalogRepository _catalog;

    public ShopProductsController(IShopCatalogRepository catalog)
    {
        _catalog = catalog;
    }

    /// <summary>Опубликованные позиции витрины с ценой и главным фото.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ТоварВитриныСписокDto>>> Get(
        [FromQuery] int? groupId,
        [FromQuery] int? categoryId,
        [FromQuery] string? categorySlug,
        [FromQuery] string? q,
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        if (categoryId is int selectedId)
        {
            var category = await _catalog.GetCategoryAsync(
                selectedId.ToString(),
                cancellationToken);

            if (category is null)
            {
                return NotFound(new { error = "Категория не найдена." });
            }

            categoryId = category.Категория.Id;
        }
        else if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            var category = await _catalog.GetCategoryAsync(
                categorySlug.Trim(),
                cancellationToken);

            if (category is null)
            {
                return NotFound(new { error = "Категория не найдена." });
            }

            categoryId = category.Категория.Id;
        }

        var items = await _catalog.GetProductsAsync(
            groupId, categoryId, q, limit, offset, cancellationToken);

        return Ok(items);
    }

    /// <summary>Карточка позиции витрины по id.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<ТоварВитриныDto>> GetById(
        int id,
        CancellationToken cancellationToken)
    {
        var item = await _catalog.GetProductAsync(id, cancellationToken);

        return item is null ? NotFound() : Ok(item);
    }

    /// <summary>Карточка позиции витрины по ЧПУ.</summary>
    [HttpGet("by-slug/{slug}")]
    public async Task<ActionResult<ТоварВитриныDto>> GetBySlug(
        string slug,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return BadRequest(new { error = "Slug не задан." });
        }

        var item = await _catalog.GetProductBySlugAsync(slug.Trim(), cancellationToken);

        return item is null ? NotFound() : Ok(item);
    }

    /// <summary>Список фото позиции витрины (с fallback на складское фото).</summary>
    [HttpGet("{id:int}/photos")]
    public async Task<ActionResult<IReadOnlyList<ФотоСсылкаDto>>> GetPhotos(
        int id,
        CancellationToken cancellationToken)
    {
        var item = await _catalog.GetProductAsync(id, cancellationToken);

        if (item is null)
        {
            return NotFound();
        }

        var photos = await _catalog.GetPhotosAsync(id, cancellationToken);

        return Ok(photos);
    }
}

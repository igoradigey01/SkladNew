using Microsoft.AspNetCore.Mvc;
using ShopApi.Dtos;
using ShopApi.Repositories;
using ShopApi.Services;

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

    /// <summary>Позиции витрины (ПоказыватьВМагазине = 1) с ценой и фото.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ТоварВитриныDto>>> Get(
        [FromQuery] int? categoryId,
        [FromQuery] int? groupId,
        [FromQuery] string? q,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var items = await _catalog.GetProductsAsync(
            categoryId, groupId, q, limit, cancellationToken);

        return Ok(items);
    }

    /// <summary>Карточка позиции витрины.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<ТоварВитриныDto>> GetById(
        int id,
        CancellationToken cancellationToken)
    {
        var item = await _catalog.GetProductAsync(id, cancellationToken);

        return item is null ? NotFound() : Ok(item);
    }

    /// <summary>Список фото позиции (доп. фото витрины или основное).</summary>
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

    /// <summary>Основное изображение позиции (Номенклатура.Фото).</summary>
    [HttpGet("{id:int}/photo")]
    public async Task<IActionResult> GetPhoto(
        int id,
        CancellationToken cancellationToken)
    {
        var bytes = await _catalog.GetPhotoAsync(id, cancellationToken);

        if (bytes is null || bytes.Length == 0)
        {
            return NotFound();
        }

        return File(bytes, ShopImage.DetectContentType(bytes));
    }
}

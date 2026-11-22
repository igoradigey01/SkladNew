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

    /// <summary>Изображение позиции (Номенклатура.Фото).</summary>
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

        return File(bytes, DetectContentType(bytes));
    }

    private static string DetectContentType(byte[] bytes)
    {
        if (bytes is [0xFF, 0xD8, 0xFF, ..])
        {
            return "image/jpeg";
        }

        if (bytes is [0x89, 0x50, 0x4E, 0x47, ..])
        {
            return "image/png";
        }

        if (bytes is [0x47, 0x49, 0x46, ..])
        {
            return "image/gif";
        }

        if (bytes is [0x42, 0x4D, ..])
        {
            return "image/bmp";
        }

        if (bytes is [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..])
        {
            return "image/webp";
        }

        return "application/octet-stream";
    }
}

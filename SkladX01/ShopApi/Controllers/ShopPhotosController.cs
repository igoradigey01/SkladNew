using Microsoft.AspNetCore.Mvc;
using ShopApi.Repositories;
using ShopApi.Services;

namespace ShopApi.Controllers;

[ApiController]
[Route("api/shop/photos")]
public class ShopPhotosController : ControllerBase
{
    private readonly IShopCatalogRepository _catalog;

    public ShopPhotosController(IShopCatalogRepository catalog)
    {
        _catalog = catalog;
    }

    /// <summary>Изображение дополнительного фото витрины (ФотоВитрины).</summary>
    [HttpGet("{photoId:int}")]
    public async Task<IActionResult> Get(
        int photoId,
        CancellationToken cancellationToken)
    {
        var bytes = await _catalog.GetWebshopPhotoAsync(photoId, cancellationToken);

        if (bytes is null || bytes.Length == 0)
        {
            return NotFound();
        }

        return File(bytes, ShopImage.DetectContentType(bytes));
    }
}

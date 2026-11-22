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

    /// <summary>Дерево групп + категории номенклатуры для витрины.</summary>
    [HttpGet]
    public async Task<ActionResult<КаталогВитриныDto>> Get(
        CancellationToken cancellationToken)
    {
        var catalog = await _catalog.GetCatalogAsync(cancellationToken);

        return Ok(catalog);
    }
}

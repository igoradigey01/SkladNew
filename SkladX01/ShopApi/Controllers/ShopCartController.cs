using Microsoft.AspNetCore.Mvc;
using ShopApi.Dtos;
using ShopApi.Repositories;

namespace ShopApi.Controllers;

[ApiController]
[Route("api/shop/cart")]
public class ShopCartController : ControllerBase
{
    private readonly IShopCatalogRepository _catalog;

    public ShopCartController(IShopCatalogRepository catalog)
    {
        _catalog = catalog;
    }

    /// <summary>
    /// Проверка клиентской корзины: актуальные цены и наличие.
    /// Запрос только читает данные и ничего не записывает.
    /// </summary>
    [HttpPost("validate")]
    public async Task<ActionResult<ПроверитьКорзинуОтветDto>> Validate(
        [FromBody] ПроверитьКорзинуDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null || request.Items.Count == 0)
        {
            return Ok(new ПроверитьКорзинуОтветDto());
        }

        if (request.Items.Count > 50)
        {
            return BadRequest(new { error = "За один раз можно проверить не больше 50 позиций." });
        }

        var items = await _catalog.ValidateCartAsync(request.Items, cancellationToken);

        return Ok(new ПроверитьКорзинуОтветDto { Items = items.ToList() });
    }
}

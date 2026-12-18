using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;

namespace SkladApi.Controllers;

[ApiController]
[Route("api/stock")]
[Authorize(Roles = AppRoles.AdminOrStorekeeper)]
public class StockController : ControllerBase
{
    private readonly IStockRepository _stock;

    public StockController(IStockRepository stock)
    {
        _stock = stock;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<StockRowDto>>> GetStock(
        [FromQuery] int warehouseId,
        [FromQuery] string? q = null,
        [FromQuery] bool includeZero = false,
        CancellationToken cancellationToken = default)
    {
        if (User?.Identity?.IsAuthenticated != true)
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        if (!User.IsInRole(AppRoles.Admin) && !User.IsInRole(AppRoles.Storekeeper))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Доступно только администратору и кладовщику." });
        }

        if (warehouseId <= 0)
        {
            return BadRequest(new { error = "Некорректный идентификатор склада." });
        }

        try
        {
            var result = await _stock.GetAsync(
                warehouseId, q, includeZero, cancellationToken);

            return result.WarehouseExists
                ? Ok(result.Rows)
                : NotFound(new { error = $"Склад {warehouseId} не найден." });
        }
        catch (PostgresException exception)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    error = "База данных недоступна: проверьте PostgreSQL.",
                    detail = exception.Message,
                });
        }
    }
}

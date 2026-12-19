using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SkladApi.Dtos;
using SkladApi.Services;

namespace SkladApi.Controllers;

/// <summary>
/// Эффективные права текущего пользователя и настройки доступа кладовщика
/// к созданию контрагентов (управляются только администратором).
/// </summary>
[ApiController]
[Route("api/counterparties")]
public class CounterpartySettingsController : ControllerBase
{
    private readonly ICounterpartyAccessService _access;
    private readonly ICounterpartyService _counterpartyService;

    public CounterpartySettingsController(
        ICounterpartyAccessService access,
        ICounterpartyService counterpartyService)
    {
        _access = access;
        _counterpartyService = counterpartyService;
    }

    [HttpGet("permissions")]
    [Authorize(Roles = AppRoles.AdminOrStorekeeper)]
    public async Task<ActionResult<ПраваКонтрагентовDto>> GetPermissions(
        CancellationToken cancellationToken)
    {
        if (!_access.IsAuthenticated(User))
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        return Ok(await _access.GetPermissionsAsync(User, cancellationToken));
    }

    [HttpGet("settings")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<ActionResult<НастройкиКонтрагентовDto>> GetSettings(
        CancellationToken cancellationToken)
    {
        if (!_access.IsAuthenticated(User))
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        if (!_access.IsAdmin(User))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Настройки доступны только администратору." });
        }

        return Ok(await _counterpartyService.GetSettingsAsync(cancellationToken));
    }

    [HttpPut("settings")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<ActionResult<НастройкиКонтрагентовDto>> UpdateSettings(
        [FromBody] ОбновитьНастройкиКонтрагентовDto? dto,
        CancellationToken cancellationToken)
    {
        if (!_access.IsAuthenticated(User))
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        if (!_access.IsAdmin(User))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Настройки доступны только администратору." });
        }

        var result = await _counterpartyService.UpdateSettingsAsync(dto, cancellationToken);

        return result.Status switch
        {
            CounterpartyWriteStatus.Ok => Ok(result.Value),
            CounterpartyWriteStatus.ValidationError => BadRequest(new { error = result.Error }),
            CounterpartyWriteStatus.Conflict => Conflict(new { error = result.Error }),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = result.Error ?? "Не удалось сохранить настройки." }),
        };
    }
}

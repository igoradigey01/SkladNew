using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SkladApi.Dtos;
using SkladApi.Services;

namespace SkladApi.Controllers;

/// <summary>
/// Управление пользователями и ролями в HRDB. Доступно только администратору.
/// </summary>
[ApiController]
[Route("api/users")]
[Authorize(Roles = AppRoles.Admin)]
public class UsersController : ControllerBase
{
    private readonly IUserAdminService _users;

    public UsersController(IUserAdminService users)
    {
        _users = users;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ПользовательAdminDto>>> GetUsers(
        CancellationToken cancellationToken)
    {
        if (AuthorizationError() is { } error)
        {
            return error;
        }

        return Ok(await _users.GetAllAsync(cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<ПользовательAdminDto>> CreateUser(
        [FromBody] СоздатьПользователяDto? dto,
        CancellationToken cancellationToken)
    {
        if (AuthorizationError() is { } error)
        {
            return error;
        }

        var result = await _users.CreateAsync(dto, cancellationToken);

        return MapResult(result, created: true);
    }

    [HttpPut("{id}/role")]
    public async Task<ActionResult<ПользовательAdminDto>> ChangeRole(
        string id,
        [FromBody] СменитьРольDto? dto,
        CancellationToken cancellationToken)
    {
        if (AuthorizationError() is { } error)
        {
            return error;
        }

        var result = await _users.ChangeRoleAsync(
            id, dto, CurrentAdminId(), cancellationToken);

        return MapResult(result, created: false);
    }

    [HttpPost("{id}/reset-password")]
    public async Task<ActionResult<ПользовательAdminDto>> ResetPassword(
        string id,
        [FromBody] СброситьПарольDto? dto,
        CancellationToken cancellationToken)
    {
        if (AuthorizationError() is { } error)
        {
            return error;
        }

        var result = await _users.ResetPasswordAsync(id, dto, cancellationToken);

        return MapResult(result, created: false);
    }

    [HttpPut("{id}/status")]
    public async Task<ActionResult<ПользовательAdminDto>> SetStatus(
        string id,
        [FromBody] ИзменитьСтатусDto? dto,
        CancellationToken cancellationToken)
    {
        if (AuthorizationError() is { } error)
        {
            return error;
        }

        var result = await _users.SetStatusAsync(
            id, dto, CurrentAdminId(), cancellationToken);

        return MapResult(result, created: false);
    }

    private string? CurrentAdminId() =>
        User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? User.FindFirstValue(ClaimTypes.Name);

    private ActionResult? AuthorizationError()
    {
        if (User?.Identity?.IsAuthenticated != true)
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        if (!User.IsInRole(AppRoles.Admin))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Управление пользователями доступно только администратору." });
        }

        return null;
    }

    private ActionResult<ПользовательAdminDto> MapResult(
        UserAdminResult<ПользовательAdminDto> result,
        bool created) =>
        result.Status switch
        {
            UserAdminStatus.Ok when created =>
                Created($"/api/users/{result.Value!.Id}", result.Value),
            UserAdminStatus.Ok => Ok(result.Value),
            UserAdminStatus.NotFound =>
                NotFound(new { error = result.Error ?? "Пользователь не найден." }),
            UserAdminStatus.ValidationError =>
                BadRequest(new { error = result.Error }),
            UserAdminStatus.Conflict =>
                Conflict(new { error = result.Error }),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = result.Error ?? "Не удалось выполнить операцию." }),
        };
}

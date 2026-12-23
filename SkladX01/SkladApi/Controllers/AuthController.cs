using HRDB.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SkladApi.Dtos;

namespace SkladApi.Controllers;

/// <summary>
/// Минимальная аутентификация по cookie ASP.NET Identity: вход, выход и
/// сведения о текущем пользователе с ролями.
/// </summary>
[ApiController]
[Route("api/auth")]
[AllowAnonymous]
public class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;

    public AuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager)
    {
        _userManager = userManager;
        _signInManager = signInManager;
    }

    [HttpPost("login")]
    public async Task<ActionResult<ПользовательDto>> Login([FromBody] ВходDto? dto)
    {
        if (dto is null ||
            string.IsNullOrWhiteSpace(dto.Логин) ||
            string.IsNullOrEmpty(dto.Пароль))
        {
            return BadRequest(new { error = "Укажите логин и пароль." });
        }

        var login = dto.Логин.Trim();
        var user = await _userManager.FindByNameAsync(login)
            ?? await _userManager.FindByEmailAsync(login);

        if (user is null)
        {
            return Unauthorized(new { error = "Неверный логин или пароль." });
        }

        var result = await _signInManager.PasswordSignInAsync(
            user,
            dto.Пароль,
            isPersistent: true,
            lockoutOnFailure: false);

        if (!result.Succeeded)
        {
            return Unauthorized(new { error = "Неверный логин или пароль." });
        }

        return Ok(await MapUserAsync(user));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return NoContent();
    }

    [HttpGet("me")]
    public async Task<ActionResult<ПользовательDto>> Me()
    {
        if (User?.Identity?.IsAuthenticated != true)
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Unauthorized(new { error = "Пользователь не найден." });
        }

        return Ok(await MapUserAsync(user));
    }

    private async Task<ПользовательDto> MapUserAsync(ApplicationUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);

        return new ПользовательDto
        {
            Id = user.Id,
            Имя = string.IsNullOrWhiteSpace(user.Фио)
                ? (user.UserName ?? string.Empty)
                : user.Фио,
            Роли = roles.ToList(),
        };
    }
}

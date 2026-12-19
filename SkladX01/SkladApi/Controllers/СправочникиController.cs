using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;

namespace SkladApi.Controllers;

/// <summary>Справочники номенклатуры для админки: Тип / Группа / Вид.</summary>
[ApiController]
[Route("api/references")]
[Authorize(Roles = AppRoles.Admin)]
public class СправочникиController : ControllerBase
{
    private readonly IСправочникиRepository _refs;

    public СправочникиController(IСправочникиRepository refs)
    {
        _refs = refs;
    }

    // ---------------- Типы ----------------

    [HttpGet("types")]
    public async Task<ActionResult<IReadOnlyList<ТипНоменклатурыDto>>> GetTypes()
        => Ok(await _refs.GetTypesAsync());

    [HttpPost("types")]
    public async Task<IActionResult> CreateType([FromBody] ИзменитьТипDto? request)
    {
        var название = request?.Название?.Trim();

        if (string.IsNullOrWhiteSpace(название))
        {
            return BadRequest(new { error = "Название типа обязательно." });
        }

        if (название.Length > 50)
        {
            return BadRequest(new { error = "Название типа длиннее 50 символов." });
        }

        var id = await _refs.CreateTypeAsync(название, request!.Описание?.Trim());

        return Created($"/api/references/types/{id}", new { id });
    }

    [HttpPatch("types/{id:int}")]
    public async Task<IActionResult> UpdateType(int id, [FromBody] ИзменитьТипDto? request)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var ok = await _refs.UpdateTypeAsync(id, request.Название?.Trim(), request.Описание?.Trim());

        return ok ? NoContent() : NotFound();
    }

    [HttpDelete("types/{id:int}")]
    public async Task<IActionResult> DeactivateType(int id)
    {
        var ok = await _refs.DeactivateTypeAsync(id);

        return ok ? NoContent() : NotFound();
    }

    // ---------------- Группы ----------------

    [HttpGet("groups")]
    public async Task<ActionResult<IReadOnlyList<СправочникDto>>> GetGroups()
        => Ok(await _refs.GetGroupsAsync());

    [HttpPost("groups")]
    public async Task<IActionResult> CreateGroup([FromBody] ИзменитьГруппуDto? request)
    {
        var название = request?.Название?.Trim();

        if (string.IsNullOrWhiteSpace(название))
        {
            return BadRequest(new { error = "Название группы обязательно." });
        }

        var id = await _refs.CreateGroupAsync(название, request!.РодительId);

        return Created($"/api/references/groups/{id}", new { id });
    }

    [HttpPatch("groups/{id:int}")]
    public async Task<IActionResult> UpdateGroup(int id, [FromBody] ИзменитьГруппуDto? request)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var ok = await _refs.UpdateGroupAsync(id, request.Название?.Trim());

        return ok ? NoContent() : NotFound();
    }

    [HttpDelete("groups/{id:int}")]
    public async Task<IActionResult> DeleteGroup(int id)
    {
        try
        {
            await _refs.DeleteGroupAsync(id);

            return NoContent();
        }
        catch (PostgresException exception) when (PostgresErrors.IsConstraintViolation(exception))
        {
            return Conflict(new
            {
                error = "Группа используется номенклатурой или категорией сайта — удаление запрещено.",
            });
        }
    }

    // ---------------- Виды ----------------

    [HttpGet("kinds")]
    public async Task<ActionResult<IReadOnlyList<СправочникDto>>> GetKinds()
        => Ok(await _refs.GetKindsAsync());

    [HttpPost("kinds")]
    public async Task<IActionResult> CreateKind([FromBody] ИзменитьВидDto? request)
    {
        var название = request?.Название?.Trim();

        if (string.IsNullOrWhiteSpace(название))
        {
            return BadRequest(new { error = "Название вида обязательно." });
        }

        var id = await _refs.CreateKindAsync(название, request!.Описание?.Trim());

        return Created($"/api/references/kinds/{id}", new { id });
    }

    [HttpPatch("kinds/{id:int}")]
    public async Task<IActionResult> UpdateKind(int id, [FromBody] ИзменитьВидDto? request)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var ok = await _refs.UpdateKindAsync(id, request.Название?.Trim(), request.Описание?.Trim());

        return ok ? NoContent() : NotFound();
    }

    [HttpDelete("kinds/{id:int}")]
    public async Task<IActionResult> DeactivateKind(int id)
    {
        var ok = await _refs.DeactivateKindAsync(id);

        return ok ? NoContent() : NotFound();
    }
}

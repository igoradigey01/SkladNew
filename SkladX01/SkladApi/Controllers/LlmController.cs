using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladApi.Services;
using SkladDB.Data;

namespace SkladApi.Controllers;

/// <summary>
/// Настройки LLM из админки и единый статус для индикатора в шапке.
/// Значения хранятся в llm-settings.json и применяются без перезапуска.
/// </summary>
[ApiController]
[Route("api/llm")]
[Authorize(Roles = AppRoles.Admin)]
public class LlmController : ControllerBase
{
    private readonly ILlmSettingsStore _store;
    private readonly LlmStatusService _status;
    private readonly IAuditService _auditService;
    private readonly SkladContext _context;
    private readonly ILogger<LlmController> _logger;

    public LlmController(
        ILlmSettingsStore store,
        LlmStatusService status,
        IAuditService auditService,
        SkladContext context,
        ILogger<LlmController> logger)
    {
        _store = store;
        _status = status;
        _auditService = auditService;
        _context = context;
        _logger = logger;
    }

    /// <summary>Снимок состояния: локальная модель, облако, интернет.</summary>
    [HttpGet("status")]
    [AllowAnonymous]
    public async Task<ActionResult<LlmStatusDto>> Status(
        [FromQuery] bool force,
        CancellationToken cancellationToken) =>
        Ok(await _status.GetStatusAsync(force, cancellationToken));

    /// <summary>Эффективные настройки (без ApiKey — только признак, что ключ задан).</summary>
    [HttpGet("settings")]
    public ActionResult<LlmSettingsDto> Settings() => Ok(_store.Read());

    [HttpPut("settings")]
    public async Task<ActionResult<LlmSettingsDto>> Update(
        [FromBody] LlmSettingsUpdateDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var errors = LlmSettingsValidator.Validate(request);

        if (errors.Count > 0)
        {
            return BadRequest(new { error = string.Join(" ", errors) });
        }

        var before = _store.Read();

        await _store.SaveAsync(request, cancellationToken);

        var after = _store.Read();

        // Настройки уже сохранены в файл: сбой аудита не должен превращать
        // успешное сохранение в ошибку для пользователя.
        try
        {
            await LogAuditAsync(before, after, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось записать аудит настроек LLM");
        }

        _logger.LogInformation(
            "Настройки LLM обновлены: Ollama={LocalEnabled}, облако={CloudEnabled}",
            after.Local.Enabled,
            after.Cloud.Enabled);

        return Ok(after);
    }

    /// <summary>Принудительная проверка связи для кнопки «Проверить».</summary>
    [HttpPost("test")]
    public async Task<ActionResult<LlmStatusDto>> Test(CancellationToken cancellationToken) =>
        Ok(await _status.GetStatusAsync(force: true, cancellationToken));

    private async Task LogAuditAsync(
        LlmSettingsDto before,
        LlmSettingsDto after,
        CancellationToken cancellationToken)
    {
        await _auditService.LogChangeAsync(
            AuditEntityTypes.LlmSettings,
            entityId: 1,
            AuditActions.Update,
            before,
            after,
            cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);
    }
}

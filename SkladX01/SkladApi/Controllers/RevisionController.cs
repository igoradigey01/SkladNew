using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;

namespace SkladApi.Controllers;

[ApiController]
[Route("api/revisions")]
[Authorize(Roles = AppRoles.AdminOrStorekeeper)]
public class RevisionController : ControllerBase
{
    private const int MaxCommentLength = 1000;
    private const decimal MaxQuantity = 999_999_999_999_999.999m;

    private readonly IRevisionRepository _revisions;
    private readonly IStockRepository _stock;

    public RevisionController(
        IRevisionRepository revisions,
        IStockRepository stock)
    {
        _revisions = revisions;
        _stock = stock;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RevisionListItemDto>>> GetRevisions(
        [FromQuery] int? warehouseId = null,
        [FromQuery] int? status = null,
        CancellationToken cancellationToken = default)
    {
        if (StaffAuthorizationError() is { } authError)
        {
            return authError;
        }

        if (warehouseId is <= 0)
        {
            return BadRequest(new { error = "Некорректный идентификатор склада." });
        }

        if (status is < 1 or > 4)
        {
            return BadRequest(new { error = "Статус ревизии: 1–4." });
        }

        try
        {
            var revisions = await _revisions.GetAllAsync(
                warehouseId, status, cancellationToken);

            return Ok(revisions);
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    [HttpGet("{code}")]
    public async Task<ActionResult<RevisionDetailDto>> GetRevision(
        string code,
        CancellationToken cancellationToken)
    {
        if (StaffAuthorizationError() is { } authError)
        {
            return authError;
        }

        try
        {
            var revision = await _revisions.GetByCodeAsync(code, cancellationToken);
            return revision is null ? NotFound() : Ok(revision);
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    [HttpPost]
    public async Task<ActionResult<IReadOnlyList<RevisionListItemDto>>> CreateRevisions(
        [FromBody] CreateRevisionsRequest? request,
        CancellationToken cancellationToken)
    {
        if (StaffAuthorizationError() is { } authError)
        {
            return authError;
        }

        if (request?.WarehouseIds is not { Count: > 0 })
        {
            return BadRequest(new { error = "Укажите хотя бы один склад." });
        }

        if (request.WarehouseIds.Any(id => id <= 0))
        {
            return BadRequest(new { error = "Некорректный идентификатор склада." });
        }

        if (request.WarehouseIds.Distinct().Count() != request.WarehouseIds.Count)
        {
            return BadRequest(new { error = "Склады не должны повторяться." });
        }

        var comment = NormalizeComment(request.Comment);
        if (comment?.Length > MaxCommentLength)
        {
            return BadRequest(new
            {
                error = $"Комментарий длиннее {MaxCommentLength} символов.",
            });
        }

        var now = DateTime.UtcNow;
        var rawDateEnd = request.DateEnd ?? now;
        if (rawDateEnd > now.AddMinutes(1))
        {
            return BadRequest(new { error = "Дата окончания ревизии не может быть в будущем." });
        }

        // Новая ревизия всегда одномоментна: DateStart = DateEnd.
        var dateEnd = rawDateEnd.Date;
        var dateStart = dateEnd;

        try
        {
            var result = await _revisions.CreateAsync(
                request.WarehouseIds, dateStart, dateEnd, comment, cancellationToken);

            return result.Status switch
            {
                RevisionOperationStatus.Успех => StatusCode(
                    StatusCodes.Status201Created, result.Revisions),
                RevisionOperationStatus.СкладНеНайден => BadRequest(new
                {
                    error = $"Склад {result.СкладId} не найден.",
                }),
                _ => StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new { error = "Не удалось создать ревизию." }),
            };
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    [HttpPost("{code}/lines")]
    public async Task<ActionResult<RevisionLineDto>> AddLine(
        string code,
        [FromBody] CreateRevisionLineRequest? request,
        CancellationToken cancellationToken)
    {
        if (StaffAuthorizationError() is { } authError)
        {
            return authError;
        }

        if (request is null || request.НоменклатураId <= 0)
        {
            return BadRequest(new { error = "Укажите номенклатуру." });
        }

        var comment = NormalizeComment(request.Comment);
        if (comment?.Length > MaxCommentLength)
        {
            return BadRequest(new
            {
                error = $"Комментарий длиннее {MaxCommentLength} символов.",
            });
        }

        try
        {
            var result = await _revisions.AddLineAsync(
                code, request.НоменклатураId, comment, cancellationToken);

            return result.Status switch
            {
                RevisionOperationStatus.Успех => StatusCode(
                    StatusCodes.Status201Created, result.Line),
                RevisionOperationStatus.РевизияНеНайдена => NotFound(),
                RevisionOperationStatus.НоменклатураНеНайдена => BadRequest(new
                {
                    error = $"Номенклатура {request.НоменклатураId} не найдена.",
                }),
                RevisionOperationStatus.Дубль => Conflict(new
                {
                    error = result.Message ?? "Позиция уже есть в ведомости.",
                }),
                RevisionOperationStatus.РевизияЗакрыта => Conflict(new
                {
                    error = result.Message ?? "Ревизия уже завершена.",
                }),
                _ => StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new { error = "Не удалось добавить строку." }),
            };
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    [HttpPatch("{code}/lines/{lineId:int}")]
    public async Task<ActionResult<RevisionLineDto>> UpdateLine(
        string code,
        int lineId,
        [FromBody] UpdateRevisionLineRequest? request,
        CancellationToken cancellationToken)
    {
        if (StaffAuthorizationError() is { } authError)
        {
            return authError;
        }

        if (request?.ActualValue is null)
        {
            return BadRequest(new { error = "Укажите фактическое количество." });
        }

        if (Math.Abs(request.ActualValue.Value) > MaxQuantity)
        {
            return BadRequest(new { error = "Фактическое количество слишком велико." });
        }

        var comment = NormalizeComment(request.Comment);
        if (comment?.Length > MaxCommentLength)
        {
            return BadRequest(new
            {
                error = $"Комментарий длиннее {MaxCommentLength} символов.",
            });
        }

        try
        {
            var result = await _revisions.UpdateLineAsync(
                code, lineId, request.ActualValue.Value, comment, cancellationToken);

            return result.Status switch
            {
                RevisionOperationStatus.Успех => Ok(result.Line),
                RevisionOperationStatus.РевизияНеНайдена => NotFound(),
                RevisionOperationStatus.СтрокаНеНайдена => NotFound(),
                RevisionOperationStatus.РевизияЗакрыта => Conflict(new
                {
                    error = result.Message ?? "Ревизия уже завершена.",
                }),
                _ => StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new { error = "Не удалось изменить строку." }),
            };
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    [HttpDelete("{code}/lines/{lineId:int}")]
    public async Task<IActionResult> DeleteLine(
        string code,
        int lineId,
        CancellationToken cancellationToken)
    {
        if (StaffAuthorizationError() is { } authError)
        {
            return authError;
        }

        try
        {
            var status = await _revisions.DeleteLineAsync(code, lineId, cancellationToken);
            return status switch
            {
                RevisionOperationStatus.Успех => NoContent(),
                RevisionOperationStatus.РевизияНеНайдена => NotFound(),
                RevisionOperationStatus.СтрокаНеНайдена => NotFound(),
                RevisionOperationStatus.РевизияЗакрыта => Conflict(new
                {
                    error = "Ревизия уже завершена или отменена.",
                }),
                _ => StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new { error = "Не удалось удалить строку." }),
            };
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    [HttpPost("{code}/refresh")]
    public async Task<ActionResult<RevisionDetailDto>> Refresh(
        string code,
        CancellationToken cancellationToken)
    {
        if (StaffAuthorizationError() is { } authError)
        {
            return authError;
        }

        try
        {
            var result = await _revisions.RefreshAsync(code, cancellationToken);
            return result.Status switch
            {
                RevisionOperationStatus.Успех => Ok(result.Revision),
                RevisionOperationStatus.РевизияНеНайдена => NotFound(),
                RevisionOperationStatus.РевизияЗакрыта => Conflict(new
                {
                    error = result.Message ?? "Ревизия уже завершена.",
                }),
                _ => StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new { error = "Не удалось пересчитать остатки." }),
            };
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    [HttpPost("{code}/complete")]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<ActionResult<CompleteRevisionResultDto>> Complete(
        string code,
        CancellationToken cancellationToken)
    {
        if (AdminAuthorizationError() is { } authError)
        {
            return authError;
        }

        try
        {
            var result = await _revisions.CompleteAsync(code, cancellationToken);
            return result.Status switch
            {
                RevisionOperationStatus.Успех => Ok(result.Result),
                RevisionOperationStatus.РевизияНеНайдена => NotFound(),
                RevisionOperationStatus.ОстатокИзменился => Conflict(new
                {
                    error = result.Message,
                    details = result.Details,
                }),
                RevisionOperationStatus.РевизияЗакрыта => Conflict(new
                {
                    error = result.Message ?? "Ревизия уже завершена.",
                }),
                _ => StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new { error = "Не удалось завершить ревизию." }),
            };
        }
        catch (PostgresException exception)
        {
            return MapPostgresError(exception);
        }
    }

    private ActionResult? StaffAuthorizationError()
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

        return null;
    }

    private ActionResult? AdminAuthorizationError()
    {
        if (User?.Identity?.IsAuthenticated != true)
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        if (!User.IsInRole(AppRoles.Admin))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new
                {
                    error = "Завершение ревизии и закрытие периода доступно только администратору.",
                });
        }

        return null;
    }

    private static string? NormalizeComment(string? comment)
    {
        var trimmed = comment?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private ActionResult MapPostgresError(PostgresException exception)
    {
        if (PostgresErrors.IsUniqueViolation(exception))
        {
            return Conflict(new
            {
                error = "Запись с такими данными уже существует.",
                detail = exception.Message,
            });
        }

        if (PostgresErrors.IsTriggerRejection(exception))
        {
            return BadRequest(new { error = exception.Message });
        }

        if (PostgresErrors.IsConstraintViolation(exception)
            || PostgresErrors.IsStringTooLong(exception))
        {
            return BadRequest(new
            {
                error = "Данные нарушают ограничения базы.",
                detail = exception.Message,
            });
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new
            {
                error = "База данных недоступна: проверьте PostgreSQL.",
                detail = exception.Message,
            });
    }
}

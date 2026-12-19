using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;
using System.Text.RegularExpressions;

namespace SkladApi.Controllers;

[ApiController]
[Route("api/suppliers")]
[Authorize(Roles = AppRoles.AdminOrStorekeeper)]
public class ПоставщикController : ControllerBase
{
    private static readonly string[] AllowedSort = ["id", "name", "city"];
    private static readonly string[] AllowedDir = ["asc", "desc"];

    private readonly IПоставщикRepository _поставщикRepository;
    private readonly IСделкаПоставщикаRepository _сделкаПоставщикаRepository;
    private readonly IПолученныйТоварRepository _полученныйТоварRepository;
    private readonly IОтданныеДеньгиRepository _отданныеДеньгиRepository;
    private readonly IAuditService _auditService;
    private readonly SkladContext _context;
    private readonly ICounterpartyAccessService? _counterpartyAccess;
    private readonly ICounterpartyService? _counterpartyService;

    public ПоставщикController(
        IПоставщикRepository поставщикRepository,
        IСделкаПоставщикаRepository сделкаПоставщикаRepository,
        IПолученныйТоварRepository полученныйТоварRepository,
        IОтданныеДеньгиRepository отданныеДеньгиRepository,
        IAuditService auditService,
        SkladContext context,
        ICounterpartyAccessService? counterpartyAccess = null,
        ICounterpartyService? counterpartyService = null)
    {
        _поставщикRepository = поставщикRepository;
        _сделкаПоставщикаRepository = сделкаПоставщикаRepository;
        _полученныйТоварRepository = полученныйТоварRepository;
        _отданныеДеньгиRepository = отданныеДеньгиRepository;
        _auditService = auditService;
        _context = context;
        _counterpartyAccess = counterpartyAccess;
        _counterpartyService = counterpartyService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ПоставщикDto>>> GetSuppliers(
        [FromQuery] string? q = null,
        [FromQuery] string? sort = null,
        [FromQuery] string? dir = null)
    {
        var sortKey = (sort ?? "name").Trim().ToLowerInvariant();
        if (!AllowedSort.Contains(sortKey))
        {
            return BadRequest(new
            {
                error = "unknown sort",
                allowed = AllowedSort,
            });
        }

        var dirKey = (dir ?? "asc").Trim().ToLowerInvariant();
        if (!AllowedDir.Contains(dirKey))
        {
            return BadRequest(new
            {
                error = "unknown dir",
                allowed = AllowedDir,
            });
        }

        var suppliers = await _поставщикRepository.GetAllAsync(
            q, sortKey, dirKey == "desc");

        return Ok(suppliers);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ПоставщикDto>> GetSupplier(int id)
    {
        var supplier = await _поставщикRepository.GetByIdAsync(id);

        return supplier is null ? NotFound() : Ok(supplier);
    }

    /// <summary>Создаёт нового поставщика. Доступно администратору и кладовщику по флагу.</summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<ПоставщикDto>> CreateSupplier(
        [FromBody] СохранитьПоставщикаDto? dto,
        CancellationToken cancellationToken)
    {
        if (_counterpartyAccess is null || _counterpartyService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError);
        }

        if (!_counterpartyAccess.IsAuthenticated(User))
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        var permissions = await _counterpartyAccess.GetPermissionsAsync(User, cancellationToken);

        if (!permissions.МожноСоздаватьПоставщиков)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Создание поставщиков запрещено администратором." });
        }

        var result = await _counterpartyService.CreateSupplierAsync(dto, cancellationToken);

        return MapSupplierResult(result, created: true);
    }

    /// <summary>Редактирует поставщика. Доступно только администратору.</summary>
    [HttpPut("{id:int}")]
    [Authorize]
    public async Task<ActionResult<ПоставщикDto>> UpdateSupplier(
        int id,
        [FromBody] СохранитьПоставщикаDto? dto,
        CancellationToken cancellationToken)
    {
        if (_counterpartyAccess is null || _counterpartyService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError);
        }

        if (!_counterpartyAccess.IsAuthenticated(User))
        {
            return Unauthorized(new { error = "Требуется вход." });
        }

        var permissions = await _counterpartyAccess.GetPermissionsAsync(User, cancellationToken);

        if (!permissions.МожноРедактироватьПоставщиков)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Редактирование поставщиков доступно только администратору." });
        }

        var result = await _counterpartyService.UpdateSupplierAsync(id, dto, cancellationToken);

        return MapSupplierResult(result, created: false);
    }

    [HttpGet("{id:int}/summary")]
    public async Task<ActionResult<ПоставщикSummaryDto>> GetSupplierSummary(int id)
    {
        var summary = await _поставщикRepository.GetSummaryAsync(id);

        return summary is null ? NotFound() : Ok(summary);
    }

    [HttpGet("{id:int}/deals")]
    public async Task<ActionResult<IReadOnlyList<СделкаПоставщикаDto>>> GetSupplierDeals(int id)
    {
        var deals = await _сделкаПоставщикаRepository.GetBySupplierIdAsync(id);

        return Ok(deals);
    }

    /// <summary>Создаёт новую сделку поставщика (поставку).</summary>
    [HttpPost("{id:int}/deals")]
    public async Task<ActionResult<СделкаПоставщикаDto>> CreateDeal(
        int id,
        [FromBody] CreateDealRequest? request)
    {
        var supplier = await _поставщикRepository.GetByIdAsync(id);
        if (supplier is null)
        {
            return NotFound(new { error = "supplier not found", supplierId = id });
        }

        var number = string.IsNullOrWhiteSpace(request?.Номер)
            ? null
            : request.Номер.Trim();

        if (number is not null)
        {
            if (number.Length > 20)
            {
                return BadRequest(new
                {
                    error = "Номер сделки длиннее 20 символов.",
                });
            }

            // R-000000/P-000000 выдают последовательности БД: ручной ввод сломал бы нумерацию.
            if (Regex.IsMatch(number, @"^(R|P)-\d{6}$", RegexOptions.IgnoreCase))
            {
                return BadRequest(new
                {
                    error = "Номер вида R-000000 или P-000000 выдаётся автоматически. " +
                            "Оставьте поле пустым или укажите другой номер.",
                });
            }
        }

        var comment = string.IsNullOrWhiteSpace(request?.Комментарий)
            ? null
            : request.Комментарий.Trim();

        if (comment?.Length > 500)
        {
            return BadRequest(new
            {
                error = "Комментарий длиннее 500 символов.",
            });
        }

        try
        {
            var deal = await _сделкаПоставщикаRepository.CreateAsync(
                id, request?.Дата, comment, number);

            return Created($"/api/suppliers/{id}/deals/{deal.Id}", deal);
        }
        catch (PostgresException exception) when (PostgresErrors.IsUniqueViolation(exception))
        {
            return Conflict(new
            {
                error = "Сделка с таким номером уже существует.",
            });
        }
    }

    [HttpGet("deals/{dealId:guid}/products")]
    public async Task<ActionResult<IReadOnlyList<ПолученныйТоварDto>>> GetDealProducts(Guid dealId)
    {
        var products = await _полученныйТоварRepository.GetByDealIdAsync(dealId);

        return Ok(products);
    }

    [HttpGet("deals/{dealId:guid}/payments")]
    public async Task<ActionResult<IReadOnlyList<ОтданныеДеньгиDto>>> GetDealPayments(Guid dealId)
    {
        var payments = await _отданныеДеньгиRepository.GetByDealIdAsync(dealId);

        return Ok(payments);
    }

    /// <summary>Создаёт приходную накладную поставщика (строки в dbo.Приход).</summary>
    [HttpPost("deals/{dealId:guid}/receipts")]
    public async Task<ActionResult<ПолученныйТоварDto>> CreateReceipt(
        Guid dealId,
        [FromBody] СоздатьПриходDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto?.Строки is not { Count: > 0 })
        {
            return BadRequest(new { error = "Нужна хотя бы одна строка." });
        }

        if (dto.Строки.Any(row => row.Количество <= 0))
        {
            return BadRequest(new { error = "Количество должно быть больше нуля." });
        }

        if (dto.Строки.Any(row => row.Цена < 0))
        {
            return BadRequest(new { error = "Цена не может быть отрицательной." });
        }

        if (dto.Комментарий?.Length > 500)
        {
            return BadRequest(new { error = "Комментарий длиннее 500 символов." });
        }

        СозданиеПриходаРезультат result;

        try
        {
            result = await _полученныйТоварRepository.CreateAsync(
                dealId,
                dto.Дата,
                dto.Комментарий,
                dto.Строки,
                dto.Возврат,
                cancellationToken);
        }
        catch (PostgresException exception) when (PostgresErrors.IsConstraintViolation(exception))
        {
            return Conflict(new
            {
                error = "Данные документа нарушают ограничения базы.",
                detail = exception.Message,
            });
        }
        catch (PostgresException exception) when (PostgresErrors.IsTriggerRejection(exception))
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (PostgresException exception)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "База данных недоступна: проверьте PostgreSQL.", detail = exception.Message });
        }

        return result.Статус switch
        {
            СозданиеПриходаСтатус.Успех =>
                StatusCode(StatusCodes.Status201Created, result.Приход),
            СозданиеПриходаСтатус.СделкаНеНайдена => NotFound(),
            СозданиеПриходаСтатус.НоменклатураНеНайдена =>
                BadRequest(new
                {
                    error = $"Номенклатура {result.НоменклатураId} не найдена.",
                }),
            СозданиеПриходаСтатус.НетСклада => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "Склад не настроен." }),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = "Не удалось сохранить приход." }),
        };
    }

    /// <summary>Выплачивает деньги поставщику по сделке.</summary>
    [HttpPost("deals/{dealId:guid}/payments")]
    public async Task<ActionResult<ОтданныеДеньгиDto>> CreatePayment(
        Guid dealId,
        [FromBody] СоздатьВыплатуDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto is null)
        {
            return BadRequest(new { error = "Нужна сумма выплаты." });
        }

        if (dto.Сумма <= 0)
        {
            return BadRequest(new { error = "Сумма должна быть больше нуля." });
        }

        if (dto.СпособОплаты is < 1 or > 3)
        {
            return BadRequest(new
            {
                error = "Способ оплаты: 1 — наличные, 2 — безналичный расчёт, 3 — банковская карта.",
            });
        }

        if (dto.НомерДокумента?.Trim().Length > 30)
        {
            return BadRequest(new { error = "Номер документа длиннее 30 символов." });
        }

        if (dto.Комментарий?.Trim().Length > 500)
        {
            return BadRequest(new { error = "Комментарий длиннее 500 символов." });
        }

        СозданиеВыплатыРезультат result;

        try
        {
            result = await _отданныеДеньгиRepository.CreateAsync(
                dealId, dto, cancellationToken);
        }
        catch (PostgresException exception) when (PostgresErrors.IsConstraintViolation(exception))
        {
            return Conflict(new
            {
                error = "Данные документа нарушают ограничения базы.",
                detail = exception.Message,
            });
        }
        catch (PostgresException exception) when (PostgresErrors.IsTriggerRejection(exception))
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (PostgresException exception)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "База данных недоступна: проверьте PostgreSQL.", detail = exception.Message });
        }

        return result.Статус switch
        {
            СозданиеВыплатыСтатус.Успех =>
                StatusCode(StatusCodes.Status201Created, result.Выплата),
            СозданиеВыплатыСтатус.СделкаНеНайдена => NotFound(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = "Не удалось сохранить выплату." }),
        };
    }

    /// <summary>Строки приходной накладной для правки.</summary>
    [HttpGet("deals/{dealId:guid}/receipts/{receiptId:guid}/rows")]
    public async Task<ActionResult<IReadOnlyList<СтрокаПриходаDto>>> GetReceiptRows(
        Guid dealId,
        Guid receiptId,
        CancellationToken cancellationToken)
    {
        var belongs = await _полученныйТоварRepository.ReceiptBelongsToDealAsync(
            dealId, receiptId, cancellationToken);

        if (!belongs)
        {
            return NotFound();
        }

        var rows = await _полученныйТоварRepository.GetRowsAsync(
            receiptId, cancellationToken);

        return Ok(rows);
    }

    /// <summary>Меняет количество и цену строк приходной накладной.</summary>
    [HttpPut("deals/{dealId:guid}/receipts/{receiptId:guid}")]
    public async Task<ActionResult<IReadOnlyList<СтрокаПриходаDto>>> UpdateReceiptRows(
        Guid dealId,
        Guid receiptId,
        [FromBody] ОбновитьПриходDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto?.Строки is not { Count: > 0 })
        {
            return BadRequest(new { error = "Нужна хотя бы одна строка." });
        }

        if (dto.Строки.Any(row => row.Количество == 0))
        {
            return BadRequest(new { error = "Количество не может быть нулевым." });
        }

        if (dto.Строки.Any(row => row.Цена < 0))
        {
            return BadRequest(new { error = "Цена не может быть отрицательной." });
        }

        if (dto.Строки.Select(row => row.Id).Distinct().Count() != dto.Строки.Count)
        {
            return BadRequest(new { error = "Строки не должны повторяться." });
        }

        var belongs = await _полученныйТоварRepository.ReceiptBelongsToDealAsync(
            dealId, receiptId, cancellationToken);

        if (!belongs)
        {
            return NotFound();
        }

        var oldRows = await _полученныйТоварRepository.GetRowsAsync(
            receiptId, cancellationToken);
        var oldById = oldRows.ToDictionary(row => row.Id);

        var changes = new List<(int Id, decimal Quantity, decimal Price, decimal Sum)>();

        foreach (var patch in dto.Строки)
        {
            if (!oldById.TryGetValue(patch.Id, out var old))
            {
                return NotFound();
            }

            var sum = Math.Round(
                patch.Количество * patch.Цена, 2, MidpointRounding.AwayFromZero);

            if (old.Количество == patch.Количество
                && old.Цена == patch.Цена
                && old.Сумма == sum)
            {
                continue;
            }

            changes.Add((patch.Id, patch.Количество, patch.Цена, sum));
        }

        if (changes.Count > 0)
        {
            foreach (var change in changes)
            {
                var entity = new Приход { Id = change.Id };
                _context.Приходы.Attach(entity);
                entity.Quantity = change.Quantity;
                entity.Price = change.Price;
                entity.Sum = change.Sum;

                var entry = _context.Entry(entity);
                entry.Property(e => e.Quantity).IsModified = true;
                entry.Property(e => e.Price).IsModified = true;
                entry.Property(e => e.Sum).IsModified = true;
            }

            var changeById = changes.ToDictionary(change => change.Id);

            var oldSnapshot = oldRows.Select(row => new
            {
                id = row.Id,
                nomenclatureId = row.НоменклатураId,
                quantity = row.Количество,
                price = row.Цена,
                sum = row.Сумма,
            }).ToList();

            var newSnapshot = oldRows.Select(row =>
            {
                if (changeById.TryGetValue(row.Id, out var change))
                {
                    return new
                    {
                        id = row.Id,
                        nomenclatureId = row.НоменклатураId,
                        quantity = change.Quantity,
                        price = change.Price,
                        sum = change.Sum,
                    };
                }

                return new
                {
                    id = row.Id,
                    nomenclatureId = row.НоменклатураId,
                    quantity = row.Количество,
                    price = row.Цена,
                    sum = row.Сумма,
                };
            }).ToList();

            await _auditService.LogChangeAsync(
                AuditEntityTypes.SupplierInvoice,
                oldRows.Min(row => row.Id),
                AuditActions.Update,
                oldSnapshot,
                newSnapshot,
                cancellationToken);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                return Conflict(new { error = "Не удалось сохранить строки прихода." });
            }
        }

        var updated = await _полученныйТоварRepository.GetRowsAsync(
            receiptId, cancellationToken);

        return Ok(updated);
    }

    /// <summary>Меняет только сумму выплаты поставщику.</summary>
    [HttpPut("deals/{dealId:guid}/payments/{id:int}")]
    public async Task<ActionResult<ОтданныеДеньгиDto>> UpdatePayment(
        Guid dealId,
        int id,
        [FromBody] ОбновитьПлатежDto? dto,
        CancellationToken cancellationToken)
    {
        if (dto is null)
        {
            return BadRequest(new { error = "Нужна новая сумма выплаты." });
        }

        if (dto.Сумма < 0)
        {
            return BadRequest(new { error = "Сумма не может быть отрицательной." });
        }

        var old = await _отданныеДеньгиRepository.GetByIdAsync(
            dealId, id, cancellationToken);

        if (old is null)
        {
            return NotFound();
        }

        if (old.Сумма == dto.Сумма)
        {
            return Ok(old);
        }

        var entity = new Деньги { Id = id };
        _context.Деньги.Attach(entity);
        entity.Sum = dto.Сумма;
        _context.Entry(entity).Property(e => e.Sum).IsModified = true;

        await _auditService.LogChangeAsync(
            AuditEntityTypes.SupplierPayment,
            id,
            AuditActions.Update,
            new { sum = old.Сумма },
            new { sum = dto.Сумма },
            cancellationToken);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "Не удалось сохранить сумму выплаты." });
        }

        return Ok(new ОтданныеДеньгиDto
        {
            Id = old.Id,
            Дата = old.Дата,
            Сумма = dto.Сумма,
            СделкаId = old.СделкаId,
            СпособОплаты = old.СпособОплаты,
            НомерДокумента = old.НомерДокумента,
            Комментарий = old.Комментарий,
            ОперацияТип = old.ОперацияТип,
        });
    }

    /// <summary>
    /// Удаляет ошибочную приходную накладную: строки dbo.Приход удаляются
    /// напрямую (шапки нет). Удаление фиксируется в AuditLog.
    /// </summary>
    [HttpDelete("deals/{dealId:guid}/receipts/{receiptId:guid}")]
    public async Task<IActionResult> DeleteReceipt(
        Guid dealId,
        Guid receiptId,
        CancellationToken cancellationToken)
    {
        var belongs = await _полученныйТоварRepository.ReceiptBelongsToDealAsync(
            dealId, receiptId, cancellationToken);

        if (!belongs)
        {
            return NotFound();
        }

        var rows = await _полученныйТоварRepository.GetRowsAsync(
            receiptId, cancellationToken);

        var snapshot = rows.Select(row => new
        {
            id = row.Id,
            nomenclatureId = row.НоменклатураId,
            quantity = row.Количество,
            price = row.Цена,
            sum = row.Сумма,
        }).ToList();

        foreach (var row in rows)
        {
            var entity = new Приход { Id = row.Id };
            _context.Приходы.Attach(entity);
            _context.Приходы.Remove(entity);
        }

        await _auditService.LogChangeAsync(
            AuditEntityTypes.SupplierInvoice,
            rows.Count > 0 ? rows.Min(row => row.Id) : 0,
            AuditActions.Delete,
            snapshot,
            null,
            cancellationToken);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "Не удалось удалить приход." });
        }

        return NoContent();
    }

    /// <summary>
    /// Удаляет ошибочную выплату поставщику. Удаление фиксируется в AuditLog.
    /// </summary>
    [HttpDelete("deals/{dealId:guid}/payments/{id:int}")]
    public async Task<IActionResult> DeletePayment(
        Guid dealId,
        int id,
        CancellationToken cancellationToken)
    {
        var old = await _отданныеДеньгиRepository.GetByIdAsync(
            dealId, id, cancellationToken);

        if (old is null)
        {
            return NotFound();
        }

        var entity = new Деньги { Id = id };
        _context.Деньги.Attach(entity);
        _context.Деньги.Remove(entity);

        await _auditService.LogChangeAsync(
            AuditEntityTypes.SupplierPayment,
            id,
            AuditActions.Delete,
            new { sum = old.Сумма, operationType = old.ОперацияТип },
            null,
            cancellationToken);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "Не удалось удалить выплату." });
        }

        return NoContent();
    }

    private ActionResult<ПоставщикDto> MapSupplierResult(
        CounterpartyWriteResult<ПоставщикDto> result,
        bool created) =>
        result.Status switch
        {
            CounterpartyWriteStatus.Ok when created =>
                CreatedAtAction(nameof(GetSupplier), new { id = result.Value!.Id }, result.Value),
            CounterpartyWriteStatus.Ok => Ok(result.Value),
            CounterpartyWriteStatus.NotFound =>
                NotFound(new { error = result.Error ?? "Поставщик не найден." }),
            CounterpartyWriteStatus.ValidationError =>
                BadRequest(new { error = result.Error }),
            CounterpartyWriteStatus.Conflict =>
                Conflict(new { error = result.Error }),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = result.Error ?? "Не удалось сохранить поставщика." }),
        };
}

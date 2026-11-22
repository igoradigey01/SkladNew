using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladDB.Data;
using SkladDB.Models;

namespace SkladApi.Controllers;

/// <summary>
/// Витринный слой веб-магазина (фаза 3): SEO-описание, наценка (метаданные),
/// порядок сортировки и дополнительные фото. Запись — только здесь (backoffice);
/// чтение для магазина — в ShopApi.
/// </summary>
[ApiController]
[Route("api/storefront")]
public class ВитринаController : ControllerBase
{
    private const int MaxSeoLength = 1000;
    private const long MaxPhotoBytes = 15 * 1024 * 1024;

    private readonly SkladContext _context;

    public ВитринаController(SkladContext context)
    {
        _context = context;
    }

    /// <summary>Оверлей позиции + список фото.</summary>
    [HttpGet("products/{nomenclatureId:int}")]
    public async Task<ActionResult<ВитринаТоварDto>> Get(
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        var exists = await _context.Номенклатуры
            .AnyAsync(item => item.Id == nomenclatureId, cancellationToken);

        if (!exists)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        var overlay = await _context.ТоварыВитрины
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.НоменклатураId == nomenclatureId, cancellationToken);

        var photos = await _context.ФотоВитрины
            .AsNoTracking()
            .Where(photo => photo.НоменклатураId == nomenclatureId)
            .OrderBy(photo => photo.Порядок)
            .ThenBy(photo => photo.Id)
            .Select(photo => new ФотоВитриныDto
            {
                Id = photo.Id,
                Порядок = photo.Порядок,
                Url = $"/api/shop/photos/{photo.Id}",
            })
            .ToListAsync(cancellationToken);

        return Ok(new ВитринаТоварDto
        {
            НоменклатураId = nomenclatureId,
            SeoОписание = overlay?.SeoОписание,
            Наценка = overlay?.Наценка,
            Порядок = overlay?.Порядок ?? 0,
            Фотографии = photos,
        });
    }

    /// <summary>Создать или обновить витринный оверлей позиции.</summary>
    [HttpPut("products/{nomenclatureId:int}")]
    public async Task<IActionResult> Upsert(
        int nomenclatureId,
        [FromBody] ОбновитьВитринуDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        if (request.SeoОписание is { Length: > MaxSeoLength })
        {
            return BadRequest(
                new { error = $"SEO-описание длиннее {MaxSeoLength} символов." });
        }

        if (request.Наценка is < 0)
        {
            return BadRequest(new { error = "Наценка не может быть отрицательной." });
        }

        var exists = await _context.Номенклатуры
            .AnyAsync(item => item.Id == nomenclatureId, cancellationToken);

        if (!exists)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        var entity = await _context.ТоварыВитрины
            .FindAsync([nomenclatureId], cancellationToken);

        if (entity is null)
        {
            entity = new ТоварВитрины { НоменклатураId = nomenclatureId };
            _context.ТоварыВитрины.Add(entity);
        }
        else
        {
            entity.ДатаИзменения = DateTime.UtcNow;
        }

        entity.SeoОписание = string.IsNullOrWhiteSpace(request.SeoОписание)
            ? null
            : request.SeoОписание.Trim();
        entity.Наценка = request.Наценка;

        if (request.Порядок is int порядок)
        {
            entity.Порядок = порядок;
        }

        await _context.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            entity.НоменклатураId,
            entity.SeoОписание,
            entity.Наценка,
            entity.Порядок,
        });
    }

    /// <summary>Добавить фото витрины к позиции (multipart/form-data, поле file).</summary>
    [HttpPost("products/{nomenclatureId:int}/photos")]
    public async Task<IActionResult> AddPhoto(
        int nomenclatureId,
        IFormFile? file,
        [FromForm] int? порядок,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "Файл фото не передан." });
        }

        if (file.Length > MaxPhotoBytes)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new { error = "Файл больше 15 МБ." });
        }

        var exists = await _context.Номенклатуры
            .AnyAsync(item => item.Id == nomenclatureId, cancellationToken);

        if (!exists)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);

        var entity = new ФотоВитрины
        {
            НоменклатураId = nomenclatureId,
            Данные = buffer.ToArray(),
            Порядок = порядок ?? await NextPhotoOrderAsync(nomenclatureId, cancellationToken),
        };

        _context.ФотоВитрины.Add(entity);
        await _context.SaveChangesAsync(cancellationToken);

        return Created(
            $"/api/shop/photos/{entity.Id}",
            new { entity.Id, entity.Порядок });
    }

    /// <summary>Удалить фото витрины.</summary>
    [HttpDelete("photos/{photoId:int}")]
    public async Task<IActionResult> DeletePhoto(
        int photoId,
        CancellationToken cancellationToken)
    {
        var entity = await _context.ФотоВитрины
            .FindAsync([photoId], cancellationToken);

        if (entity is null)
        {
            return NotFound();
        }

        _context.ФотоВитрины.Remove(entity);
        await _context.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    private async Task<int> NextPhotoOrderAsync(
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        var max = await _context.ФотоВитрины
            .Where(photo => photo.НоменклатураId == nomenclatureId)
            .Select(photo => (int?)photo.Порядок)
            .MaxAsync(cancellationToken);

        return (max ?? -1) + 1;
    }
}

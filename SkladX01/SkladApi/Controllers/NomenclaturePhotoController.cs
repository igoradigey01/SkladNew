using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;

namespace SkladApi.Controllers;

/// <summary>
/// Складское фото номенклатуры (1:1). Файл пишется в хранилище,
/// в БД остаётся только путь; публично его раздаёт ShopApi.
/// </summary>
[ApiController]
[Route("api/nomenclature/{nomenclatureId:int}/photo")]
[Authorize(Roles = AppRoles.AdminOrStorekeeper)]
public class NomenclaturePhotoController : ControllerBase
{
    private readonly SkladContext _context;
    private readonly MediaStorage _media;

    public NomenclaturePhotoController(SkladContext context, MediaStorage media)
    {
        _context = context;
        _media = media;
    }

    /// <summary>Ссылка на складское фото.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        var photo = await _context.ФотоНоменклатуры
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.НоменклатураId == nomenclatureId,
                cancellationToken);

        if (photo is null)
        {
            return NotFound();
        }

        return Ok(new { url = _media.GetPublicUrl(photo.ОтносительныйПуть) });
    }

    /// <summary>Загрузить или заменить складское фото.</summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.Admin)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 20 * 1024 * 1024)]
    public async Task<IActionResult> Upload(
        int nomenclatureId,
        [FromForm] IFormFile? file,
        CancellationToken cancellationToken)
    {
        var exists = await _context.Номенклатуры
            .AnyAsync(item => item.Id == nomenclatureId, cancellationToken);

        if (!exists)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        MediaFileInfo info;

        try
        {
            info = await _media.SaveAsync(file, nomenclatureId, "warehouse", cancellationToken);
        }
        catch (MediaValidationException exception)
        {
            return StatusCode(exception.StatusCode, new { error = exception.Message });
        }

        var entity = await _context.ФотоНоменклатуры
            .FirstOrDefaultAsync(item => item.НоменклатураId == nomenclatureId, cancellationToken);
        var oldPath = entity?.ОтносительныйПуть;

        if (entity is null)
        {
            entity = new ФотоНоменклатуры { НоменклатураId = nomenclatureId };
            _context.ФотоНоменклатуры.Add(entity);
        }

        entity.ОтносительныйПуть = info.RelativePath;
        entity.ОригинальноеИмя = info.OriginalName;
        entity.ContentType = info.ContentType;
        entity.ДатаИзменения = DateTime.UtcNow;

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            _media.Delete(info.RelativePath);
            throw;
        }

        if (!string.IsNullOrWhiteSpace(oldPath) && oldPath != info.RelativePath)
        {
            _media.Delete(oldPath);
        }

        return Ok(new { url = _media.GetPublicUrl(info.RelativePath) });
    }

    /// <summary>Удалить складское фото: строка в БД, затем файл.</summary>
    [HttpDelete]
    [Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> Delete(
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        var entity = await _context.ФотоНоменклатуры
            .FirstOrDefaultAsync(
                item => item.НоменклатураId == nomenclatureId,
                cancellationToken);

        if (entity is null)
        {
            return NotFound();
        }

        var path = entity.ОтносительныйПуть;
        _context.ФотоНоменклатуры.Remove(entity);
        await _context.SaveChangesAsync(cancellationToken);
        _media.Delete(path);

        return NoContent();
    }
}

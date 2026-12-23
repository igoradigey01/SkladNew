using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;

namespace SkladApi.Controllers;

/// <summary>
/// PIM-слой витрины: публикация, ЧПУ, контент, атрибуты и фото.
/// Запись — только здесь (backoffice); публичное чтение — в ShopApi.
/// </summary>
[ApiController]
[Route("api/storefront")]
[Authorize(Roles = AppRoles.Admin)]
public class ВитринаController : ControllerBase
{
    private const int MaxSeoLength = 1000;
    private const int MaxShortDescriptionLength = 500;
    private const int MaxFullDescriptionLength = 4000;
    private const int MaxMetaTitleLength = 200;
    private const int MaxWebTitleLength = 200;
    private const int MaxSlugLength = 160;
    private const int MaxAttributeNameLength = 200;
    private const int MaxAttributeValueLength = 500;
    private const int MaxAttributes = 100;

    private readonly SkladContext _context;
    private readonly MediaStorage _media;

    public ВитринаController(SkladContext context, MediaStorage media)
    {
        _context = context;
        _media = media;
    }

    /// <summary>Витринное представление позиции + фото + атрибуты.</summary>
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

        return Ok(await BuildDtoAsync(nomenclatureId, cancellationToken));
    }

    /// <summary>Создать или обновить витринное представление позиции.</summary>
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

        var validation = Validate(request);

        if (validation is not null)
        {
            return BadRequest(new { error = validation });
        }

        var nomenclature = await _context.Номенклатуры
            .FirstOrDefaultAsync(item => item.Id == nomenclatureId, cancellationToken);

        if (nomenclature is null)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        if (request.КатегорияСайтаId is int categoryId
            && !await _context.КатегорииСайта
                .AsNoTracking()
                .AnyAsync(item => item.Id == categoryId, cancellationToken))
        {
            return BadRequest(new { error = "Витринная категория не найдена." });
        }

        var entity = await _context.ТоварыВитрины
            .FirstOrDefaultAsync(item => item.НоменклатураId == nomenclatureId, cancellationToken);

        if (entity is null)
        {
            entity = new ТоварВитрины { НоменклатураId = nomenclatureId };
            _context.ТоварыВитрины.Add(entity);
        }
        else
        {
            entity.ДатаИзменения = DateTime.UtcNow;
        }

        var published = request.Опубликован ?? entity.Опубликован;
        var titleForSlug = FirstNonEmpty(request.НазваниеВитрины, nomenclature.Название);
        var requestedSlug = SlugGenerator.Generate(request.Slug);

        if (!string.IsNullOrEmpty(requestedSlug))
        {
            var conflict = await _context.ТоварыВитрины
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.Slug == requestedSlug
                        && item.НоменклатураId != nomenclatureId,
                    cancellationToken);

            if (conflict is not null)
            {
                var suggestion = await SuggestUniqueSlugAsync(requestedSlug, nomenclatureId, cancellationToken);

                return Conflict(new
                {
                    error = "Slug уже занят другой позицией.",
                    suggestedSlug = suggestion,
                });
            }
        }
        else if (published)
        {
            requestedSlug = await SuggestUniqueSlugAsync(
                SlugGenerator.Generate(titleForSlug),
                nomenclatureId,
                cancellationToken);
        }

        entity.Опубликован = published;
        entity.НазваниеВитрины = Normalize(request.НазваниеВитрины);
        entity.Slug = string.IsNullOrWhiteSpace(requestedSlug) ? null : requestedSlug;
        entity.КраткоеОписание = Normalize(request.КраткоеОписание);
        entity.ПолноеОписание = Normalize(request.ПолноеОписание);
        entity.MetaTitle = Normalize(request.MetaTitle);
        entity.SeoОписание = Normalize(request.SeoОписание);
        entity.Наценка = request.Наценка;

        if (request.Порядок is int order)
        {
            entity.Порядок = order;
        }

        entity.КатегорияСайтаId = request.КатегорияСайтаId;

        try
        {
            if (request.Атрибуты is not null)
            {
                await ReplaceAttributesAsync(
                    nomenclatureId,
                    request.Атрибуты,
                    cancellationToken);
            }

            // SaveChanges атомарен: оверлей и значения атрибутов уходят одной транзакцией.
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return Conflict(new
            {
                error = "Slug уже занят другой позицией.",
                suggestedSlug = await SuggestUniqueSlugAsync(
                    SlugGenerator.Generate(request.Slug ?? titleForSlug),
                    nomenclatureId,
                    cancellationToken),
            });
        }

        return Ok(await BuildDtoAsync(nomenclatureId, cancellationToken));
    }

    /// <summary>Подсказка уникального ЧПУ по названию.</summary>
    [HttpGet("slug-suggestion")]
    public async Task<ActionResult> SuggestSlug(
        [FromQuery] string? title,
        [FromQuery] int? excludeId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return BadRequest(new { error = "Параметр title обязателен." });
        }

        var baseSlug = SlugGenerator.Generate(title);
        var slug = await SuggestUniqueSlugAsync(
            string.IsNullOrWhiteSpace(baseSlug) ? "product" : baseSlug,
            excludeId,
            cancellationToken);

        return Ok(new { slug });
    }

    /// <summary>Загрузить одно или несколько фото витрины.</summary>
    [HttpPost("products/{nomenclatureId:int}/photos")]
    [RequestSizeLimit(100 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 100 * 1024 * 1024)]
    public async Task<IActionResult> AddPhotos(
        int nomenclatureId,
        [FromForm] List<IFormFile>? files,
        CancellationToken cancellationToken)
    {
        if (files is null || files.Count == 0 || files.All(file => file.Length == 0))
        {
            return BadRequest(new { error = "Файлы фото не переданы." });
        }

        var exists = await _context.Номенклатуры
            .AnyAsync(item => item.Id == nomenclatureId, cancellationToken);

        if (!exists)
        {
            return NotFound(new { error = "Номенклатура не найдена." });
        }

        var existing = await _context.ФотоВитрины
            .Where(photo => photo.НоменклатураId == nomenclatureId)
            .ToListAsync(cancellationToken);

        var filesToAdd = files.Where(file => file.Length > 0).ToList();

        if (existing.Count + filesToAdd.Count > _media.MaxPhotosPerProduct)
        {
            return BadRequest(new
            {
                error = $"У товара не может быть больше {_media.MaxPhotosPerProduct} фото.",
            });
        }

        var nextOrder = existing.Count == 0
            ? 0
            : existing.Max(photo => photo.Порядок) + 1;
        var hasMain = existing.Any(photo => photo.ЭтоГлавное);
        var saved = new List<(MediaFileInfo Info, ФотоВитрины Entity)>();

        try
        {
            for (var index = 0; index < filesToAdd.Count; index++)
            {
                var info = await _media.SaveAsync(
                    filesToAdd[index],
                    nomenclatureId,
                    "products",
                    cancellationToken);

                var entity = new ФотоВитрины
                {
                    НоменклатураId = nomenclatureId,
                    ОтносительныйПуть = info.RelativePath,
                    ОригинальноеИмя = info.OriginalName,
                    ContentType = info.ContentType,
                    Alt = AltFromFileName(info.OriginalName),
                    ЭтоГлавное = !hasMain && index == 0,
                    Порядок = nextOrder + index,
                };

                saved.Add((info, entity));
                _context.ФотоВитрины.Add(entity);
            }

            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (MediaValidationException exception)
        {
            foreach (var (info, _) in saved)
            {
                _media.Delete(info.RelativePath);
            }

            return StatusCode(exception.StatusCode, new { error = exception.Message });
        }
        catch
        {
            foreach (var (info, _) in saved)
            {
                _media.Delete(info.RelativePath);
            }

            throw;
        }

        var result = await _context.ФотоВитрины
            .AsNoTracking()
            .Where(photo => photo.НоменклатураId == nomenclatureId)
            .OrderByDescending(photo => photo.ЭтоГлавное)
            .ThenBy(photo => photo.Порядок)
            .ThenBy(photo => photo.Id)
            .ToListAsync(cancellationToken);

        return Ok(result.Select(ToPhotoDto).ToList());
    }

    /// <summary>Изменить порядок фото и/или назначить главное.</summary>
    [HttpPut("products/{nomenclatureId:int}/photos/order")]
    public async Task<IActionResult> ReorderPhotos(
        int nomenclatureId,
        [FromBody] ОбновитьПорядокФотоДто? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var photos = await _context.ФотоВитрины
            .Where(photo => photo.НоменклатураId == nomenclatureId)
            .ToListAsync(cancellationToken);

        if (photos.Count == 0)
        {
            return NotFound(new { error = "У позиции нет фото." });
        }

        var byId = photos.ToDictionary(photo => photo.Id);
        var orderById = request.Items
            .GroupBy(item => item.Id)
            .ToDictionary(group => group.Key, group => group.Last().Порядок);

        if (orderById.Keys.Any(id => !byId.ContainsKey(id)))
        {
            return BadRequest(new { error = "В списке есть чужое фото." });
        }

        foreach (var (id, order) in orderById)
        {
            byId[id].Порядок = order;
        }

        if (request.ГлавноеId is int mainId)
        {
            if (!byId.ContainsKey(mainId))
            {
                return BadRequest(new { error = "Главное фото не принадлежит позиции." });
            }

            foreach (var photo in photos)
            {
                photo.ЭтоГлавное = photo.Id == mainId;
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>Изменить alt, порядок или признак главного фото.</summary>
    [HttpPatch("photos/{photoId:int}")]
    public async Task<IActionResult> PatchPhoto(
        int photoId,
        [FromBody] ОбновитьФотоДто? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var photo = await _context.ФотоВитрины
            .FirstOrDefaultAsync(item => item.Id == photoId, cancellationToken);

        if (photo is null)
        {
            return NotFound();
        }

        if (request.Alt is not null)
        {
            var alt = request.Alt.Trim();

            if (alt.Length > 300)
            {
                return BadRequest(new { error = "Alt длиннее 300 символов." });
            }

            photo.Alt = string.IsNullOrWhiteSpace(alt) ? null : alt;
        }

        if (request.Порядок is int order)
        {
            photo.Порядок = order;
        }

        if (request.ЭтоГлавное == true)
        {
            var siblings = await _context.ФотоВитрины
                .Where(item => item.НоменклатураId == photo.НоменклатураId)
                .ToListAsync(cancellationToken);

            foreach (var sibling in siblings)
            {
                sibling.ЭтоГлавное = sibling.Id == photo.Id;
            }
        }
        else if (request.ЭтоГлавное == false)
        {
            photo.ЭтоГлавное = false;
        }

        photo.ДатаИзменения = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    /// <summary>Удалить фото: строка в БД, затем файл на диске.</summary>
    [HttpDelete("photos/{photoId:int}")]
    public async Task<IActionResult> DeletePhoto(
        int photoId,
        CancellationToken cancellationToken)
    {
        var photo = await _context.ФотоВитрины
            .FirstOrDefaultAsync(item => item.Id == photoId, cancellationToken);

        if (photo is null)
        {
            return NotFound();
        }

        var wasMain = photo.ЭтоГлавное;
        var nomenclatureId = photo.НоменклатураId;
        var path = photo.ОтносительныйПуть;

        _context.ФотоВитрины.Remove(photo);
        await _context.SaveChangesAsync(cancellationToken);

        if (wasMain)
        {
            var next = await _context.ФотоВитрины
                .Where(item => item.НоменклатураId == nomenclatureId)
                .OrderBy(item => item.Порядок)
                .ThenBy(item => item.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (next is not null)
            {
                next.ЭтоГлавное = true;
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        _media.Delete(path);
        return NoContent();
    }

    private async Task<ВитринаТоварDto> BuildDtoAsync(
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        var overlay = await _context.ТоварыВитрины
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.НоменклатураId == nomenclatureId, cancellationToken);

        var photoRows = await _context.ФотоВитрины
            .AsNoTracking()
            .Where(photo => photo.НоменклатураId == nomenclatureId)
            .OrderByDescending(photo => photo.ЭтоГлавное)
            .ThenBy(photo => photo.Порядок)
            .ThenBy(photo => photo.Id)
            .ToListAsync(cancellationToken);

        var attributeRows = await _context.ЗначенияВитринныхАтрибутов
            .AsNoTracking()
            .Where(value => value.НоменклатураId == nomenclatureId)
            .Join(
                _context.ВитринныеАтрибуты.AsNoTracking(),
                value => value.АтрибутId,
                attribute => attribute.Id,
                (value, attribute) => new { value, attribute })
            .OrderBy(item => item.attribute.Порядок)
            .ThenBy(item => item.value.Порядок)
            .ThenBy(item => item.attribute.Название)
            .Select(item => new ВитринныйАтрибутDto
            {
                Id = item.attribute.Id,
                Название = item.attribute.Название,
                Код = item.attribute.Код,
                Значение = item.value.Значение,
                Порядок = item.value.Порядок,
            })
            .ToListAsync(cancellationToken);

        var warehousePhoto = await _context.ФотоНоменклатуры
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.НоменклатураId == nomenclatureId, cancellationToken);

        var groupId = await _context.Номенклатуры
            .AsNoTracking()
            .Where(item => item.Id == nomenclatureId)
            .Select(item => item.ГруппаId)
            .FirstOrDefaultAsync(cancellationToken);

        var autoCategory = groupId is int defaultGroupId
            ? await _context.КатегорииСайта
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.СкладскаяГруппаId == defaultGroupId,
                    cancellationToken)
            : null;

        var explicitCategory = overlay?.КатегорияСайтаId is int categoryId
            ? await _context.КатегорииСайта
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == categoryId, cancellationToken)
            : null;

        return new ВитринаТоварDto
        {
            НоменклатураId = nomenclatureId,
            Опубликован = overlay?.Опубликован ?? false,
            НазваниеВитрины = overlay?.НазваниеВитрины,
            Slug = overlay?.Slug,
            КраткоеОписание = overlay?.КраткоеОписание,
            ПолноеОписание = overlay?.ПолноеОписание,
            MetaTitle = overlay?.MetaTitle,
            SeoОписание = overlay?.SeoОписание,
            Наценка = overlay?.Наценка,
            Порядок = overlay?.Порядок ?? 0,
            КатегорияСайтаId = overlay?.КатегорияСайтаId,
            АвтоКатегорияId = autoCategory?.Id,
            АвтоКатегорияНазвание = autoCategory?.Название,
            ЭффективнаяКатегорияНазвание = explicitCategory?.Название ?? autoCategory?.Название,
            СкладскоеФотоУрл = warehousePhoto is null
                ? null
                : _media.GetPublicUrl(warehousePhoto.ОтносительныйПуть),
            Фотографии = photoRows.Select(ToPhotoDto).ToList(),
            Атрибуты = attributeRows,
        };
    }

    private ФотоВитриныDto ToPhotoDto(ФотоВитрины photo) => new()
    {
        Id = photo.Id,
        Url = _media.GetPublicUrl(photo.ОтносительныйПуть),
        ОригинальноеИмя = photo.ОригинальноеИмя,
        Alt = photo.Alt,
        ЭтоГлавное = photo.ЭтоГлавное,
        Порядок = photo.Порядок,
    };

    private async Task ReplaceAttributesAsync(
        int nomenclatureId,
        IReadOnlyList<ВитринныйАтрибутDto> rows,
        CancellationToken cancellationToken)
    {
        var existingValues = await _context.ЗначенияВитринныхАтрибутов
            .Where(value => value.НоменклатураId == nomenclatureId)
            .ToListAsync(cancellationToken);

        _context.ЗначенияВитринныхАтрибутов.RemoveRange(existingValues);

        var attributes = await _context.ВитринныеАтрибуты
            .ToListAsync(cancellationToken);
        var byName = attributes.ToDictionary(
            attribute => attribute.Название,
            StringComparer.OrdinalIgnoreCase);

        var normalized = rows
            .Select(row => new
            {
                Название = row.Название?.Trim() ?? string.Empty,
                Значение = row.Значение?.Trim() ?? string.Empty,
                row.Порядок,
            })
            .Where(row => row.Название.Length > 0 && row.Значение.Length > 0)
            .GroupBy(row => row.Название, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Last())
            .OrderBy(row => row.Порядок)
            .Take(MaxAttributes)
            .ToList();

        for (var index = 0; index < normalized.Count; index++)
        {
            var row = normalized[index];

            if (!byName.TryGetValue(row.Название, out var attribute))
            {
                attribute = new ВитринныйАтрибут
                {
                    Название = row.Название,
                    Код = SuggestUniqueAttributeCode(row.Название, attributes),
                    ПоказыватьВФильтрах = true,
                    Порядок = attributes.Count,
                };

                attributes.Add(attribute);
                byName[attribute.Название] = attribute;
                _context.ВитринныеАтрибуты.Add(attribute);
            }

            _context.ЗначенияВитринныхАтрибутов.Add(new ЗначениеВитринногоАтрибута
            {
                НоменклатураId = nomenclatureId,
                Атрибут = attribute,
                Значение = row.Значение,
                Порядок = index,
            });
        }
    }

    private static string SuggestUniqueAttributeCode(
        string name,
        IReadOnlyList<ВитринныйАтрибут> existing)
    {
        var baseCode = SlugGenerator.Generate(name, 100);

        if (string.IsNullOrWhiteSpace(baseCode))
        {
            baseCode = "attribute";
        }

        var code = baseCode;
        var suffix = 2;

        while (existing.Any(attribute => string.Equals(
                   attribute.Код,
                   code,
                   StringComparison.OrdinalIgnoreCase)))
        {
            code = $"{baseCode}-{suffix++}";
        }

        return code;
    }

    private async Task<string> SuggestUniqueSlugAsync(
        string baseSlug,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var slug = string.IsNullOrWhiteSpace(baseSlug) ? "product" : baseSlug;
        var suffix = 2;

        while (await _context.ТоварыВитрины
                   .AsNoTracking()
                   .AnyAsync(
                       item => item.Slug == slug
                           && (excludeId == null || item.НоменклатураId != excludeId),
                       cancellationToken))
        {
            slug = $"{baseSlug}-{suffix++}";

            if (slug.Length > MaxSlugLength)
            {
                slug = slug[..MaxSlugLength].TrimEnd('-');
            }
        }

        return slug;
    }

    private static string? Validate(ОбновитьВитринуDto request)
    {
        if (request.НазваниеВитрины is { Length: > MaxWebTitleLength })
        {
            return $"Название витрины длиннее {MaxWebTitleLength} символов.";
        }

        if (request.Slug is { Length: > MaxSlugLength })
        {
            return $"Slug длиннее {MaxSlugLength} символов.";
        }

        if (request.КраткоеОписание is { Length: > MaxShortDescriptionLength })
        {
            return $"Краткое описание длиннее {MaxShortDescriptionLength} символов.";
        }

        if (request.ПолноеОписание is { Length: > MaxFullDescriptionLength })
        {
            return $"Полное описание длиннее {MaxFullDescriptionLength} символов.";
        }

        if (request.MetaTitle is { Length: > MaxMetaTitleLength })
        {
            return $"MetaTitle длиннее {MaxMetaTitleLength} символов.";
        }

        if (request.SeoОписание is { Length: > MaxSeoLength })
        {
            return $"SEO-описание длиннее {MaxSeoLength} символов.";
        }

        if (request.Наценка is < 0)
        {
            return "Наценка не может быть отрицательной.";
        }

        if (request.Атрибуты is { Count: > MaxAttributes })
        {
            return $"Слишком много атрибутов (максимум {MaxAttributes}).";
        }

        if (request.Атрибуты is not null)
        {
            foreach (var attribute in request.Атрибуты)
            {
                if (attribute.Название?.Trim().Length > MaxAttributeNameLength)
                {
                    return $"Название атрибута длиннее {MaxAttributeNameLength} символов.";
                }

                if (attribute.Значение?.Trim().Length > MaxAttributeValueLength)
                {
                    return $"Значение атрибута длиннее {MaxAttributeValueLength} символов.";
                }
            }
        }

        return null;
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

    private static string? AltFromFileName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).Trim();
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        PostgresErrors.IsUniqueViolation(exception);
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;

namespace SkladApi.Controllers;

/// <summary>
/// Витринные категории сайта: отдельное дерево от складской классификации.
/// Явная привязка товара (ТоварВитрины.КатегорияСайтаId) имеет приоритет над
/// категорией по складской группе (КатегорииСайта.СкладскаяГруппаId).
/// </summary>
[ApiController]
[Route("api/storefront/categories")]
[Authorize(Roles = AppRoles.Admin)]
public class КатегорииСайтаController : ControllerBase
{
    private const int MaxNameLength = 150;
    private const int MaxSlugLength = 160;
    private const int MaxMetaTitleLength = 200;
    private const int MaxMetaDescriptionLength = 500;
    private const int MaxDepth = 100;

    private readonly SkladContext _context;
    private readonly MediaStorage _media;

    public КатегорииСайтаController(SkladContext context, MediaStorage media)
    {
        _context = context;
        _media = media;
    }

    /// <summary>Плоский список в порядке дерева: уровень, счётчики, группа.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<КатегорияСайтаDto>>> GetAll(
        CancellationToken cancellationToken)
    {
        return Ok(await BuildListAsync(cancellationToken));
    }

    /// <summary>Одна категория для формы редактирования.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<КатегорияСайтаDto>> GetById(
        int id,
        CancellationToken cancellationToken)
    {
        var categories = await BuildListAsync(cancellationToken);
        var category = categories.FirstOrDefault(item => item.Id == id);

        return category is null
            ? NotFound(new { error = "Категория не найдена." })
            : Ok(category);
    }

    /// <summary>Создать корневую или дочернюю категорию.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] ИзменитьКатегориюСайтаDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var validation = await ValidateAsync(request, null, cancellationToken);

        if (validation is not null)
        {
            return StatusCode(validation.StatusCode, new { error = validation.Error });
        }

        var name = request.Название!.Trim();
        var requestedSlug = SlugGenerator.Generate(request.Slug, MaxSlugLength);

        if (!string.IsNullOrEmpty(requestedSlug)
            && await _context.КатегорииСайта.AsNoTracking()
                .AnyAsync(item => item.Slug == requestedSlug, cancellationToken))
        {
            return Conflict(new
            {
                error = "Slug уже занят другой категорией.",
                suggestedSlug = await SuggestUniqueSlugAsync(
                    requestedSlug,
                    null,
                    cancellationToken),
            });
        }

        var slug = string.IsNullOrEmpty(requestedSlug)
            ? await SuggestUniqueSlugAsync(
                SlugGenerator.Generate(name, MaxSlugLength),
                null,
                cancellationToken)
            : requestedSlug;

        var entity = new КатегорияСайта
        {
            РодительId = request.РодительId,
            Название = name,
            Slug = slug,
            Порядок = await NextOrderAsync(request.РодительId, null, cancellationToken),
            Показывать = request.Показывать ?? true,
            СкладскаяГруппаId = request.СкладскаяГруппаId,
            MetaTitle = Normalize(request.MetaTitle),
            MetaDescription = Normalize(request.MetaDescription),
        };

        _context.КатегорииСайта.Add(entity);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return Conflict(new
            {
                error = "Slug или складская группа уже заняты.",
                suggestedSlug = await SuggestUniqueSlugAsync(
                    requestedSlug,
                    null,
                    cancellationToken),
            });
        }

        var created = await GetDtoAsync(entity.Id, cancellationToken);

        return created is null
            ? Created($"/api/storefront/categories/{entity.Id}", new { id = entity.Id })
            : Created($"/api/storefront/categories/{entity.Id}", created);
    }

    /// <summary>Изменить категорию (кроме обложки — для неё отдельные маршруты).</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] ИзменитьКатегориюСайтаDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var entity = await _context.КатегорииСайта
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (entity is null)
        {
            return NotFound(new { error = "Категория не найдена." });
        }

        var validation = await ValidateAsync(request, id, cancellationToken);

        if (validation is not null)
        {
            return StatusCode(validation.StatusCode, new { error = validation.Error });
        }

        var name = request.Название!.Trim();
        var requestedSlug = SlugGenerator.Generate(request.Slug, MaxSlugLength);
        string slug;

        if (!string.IsNullOrEmpty(requestedSlug))
        {
            if (await _context.КатегорииСайта.AsNoTracking()
                    .AnyAsync(
                        item => item.Slug == requestedSlug && item.Id != id,
                        cancellationToken))
            {
                return Conflict(new
                {
                    error = "Slug уже занят другой категорией.",
                    suggestedSlug = await SuggestUniqueSlugAsync(
                        requestedSlug,
                        id,
                        cancellationToken),
                });
            }

            slug = requestedSlug;
        }
        else
        {
            slug = await SuggestUniqueSlugAsync(
                SlugGenerator.Generate(name, MaxSlugLength),
                id,
                cancellationToken);
        }

        var oldParentId = entity.РодительId;
        var parentChanged = oldParentId != request.РодительId;

        entity.Название = name;
        entity.Slug = slug;
        entity.РодительId = request.РодительId;
        entity.Показывать = request.Показывать ?? entity.Показывать;
        entity.СкладскаяГруппаId = request.СкладскаяГруппаId;
        entity.MetaTitle = Normalize(request.MetaTitle);
        entity.MetaDescription = Normalize(request.MetaDescription);

        if (parentChanged)
        {
            entity.Порядок = await NextOrderAsync(
                request.РодительId,
                id,
                cancellationToken);
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken);

            if (parentChanged)
            {
                await NormalizeSiblingsAsync(oldParentId, cancellationToken);
                await NormalizeSiblingsAsync(request.РодительId, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return Conflict(new
            {
                error = "Slug или складская группа уже заняты.",
                suggestedSlug = await SuggestUniqueSlugAsync(
                    requestedSlug,
                    id,
                    cancellationToken),
            });
        }

        return Ok(await GetDtoAsync(id, cancellationToken));
    }

    /// <summary>Удалить категорию, если у неё нет детей и товаров.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var entity = await _context.КатегорииСайта
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (entity is null)
        {
            return NotFound(new { error = "Категория не найдена." });
        }

        if (await _context.КатегорииСайта
                .AnyAsync(item => item.РодительId == id, cancellationToken))
        {
            return Conflict(new
            {
                error = "Сначала удалите или перенесите дочерние категории.",
            });
        }

        if (await _context.ТоварыВитрины
                .AnyAsync(item => item.КатегорияСайтаId == id, cancellationToken))
        {
            return Conflict(new
            {
                error = "К категории привязаны товары. Сначала переназначьте их.",
            });
        }

        if (entity.СкладскаяГруппаId is int groupId
            && await _context.Номенклатуры
                .AnyAsync(item => item.ГруппаId == groupId, cancellationToken))
        {
            return Conflict(new
            {
                error = "По складской группе категории есть товары. "
                    + "Сначала смените группу или переназначьте товары.",
            });
        }

        var parentId = entity.РодительId;
        var imagePath = entity.ОбложкаПуть;

        _context.КатегорииСайта.Remove(entity);
        await _context.SaveChangesAsync(cancellationToken);

        if (parentId is not null)
        {
            await NormalizeSiblingsAsync(parentId, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        _media.Delete(imagePath);

        return NoContent();
    }

    /// <summary>Переключить видимость категории (видимость наследуется детьми).</summary>
    [HttpPatch("{id:int}/visibility")]
    public async Task<IActionResult> SetVisibility(
        int id,
        [FromBody] ИзменитьВидимостьКатегорииDto? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { error = "Тело запроса пусто." });
        }

        var entity = await _context.КатегорииСайта
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (entity is null)
        {
            return NotFound(new { error = "Категория не найдена." });
        }

        entity.Показывать = request.Показывать;
        await _context.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    /// <summary>Переместить категорию на одну позицию среди соседей.</summary>
    [HttpPatch("{id:int}/move")]
    public async Task<IActionResult> Move(
        int id,
        [FromBody] ПереместитьКатегориюDto? request,
        CancellationToken cancellationToken)
    {
        var direction = request?.Направление?.Trim().ToLowerInvariant();

        if (direction is not ("вверх" or "вниз" or "up" or "down"))
        {
            return BadRequest(new { error = "Направление: «вверх» или «вниз»." });
        }

        var entity = await _context.КатегорииСайта
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (entity is null)
        {
            return NotFound(new { error = "Категория не найдена." });
        }

        var siblings = await _context.КатегорииСайта
            .Where(item => item.РодительId == entity.РодительId)
            .OrderBy(item => item.Порядок)
            .ThenBy(item => item.Название)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

        var index = siblings.FindIndex(item => item.Id == id);
        var target = direction is "вверх" or "up" ? index - 1 : index + 1;

        if (index < 0 || target < 0 || target >= siblings.Count)
        {
            return NoContent();
        }

        (siblings[index], siblings[target]) = (siblings[target], siblings[index]);

        for (var position = 0; position < siblings.Count; position++)
        {
            siblings[position].Порядок = position;
        }

        await _context.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    /// <summary>Загрузить или заменить обложку категории.</summary>
    [HttpPost("{id:int}/image")]
    [RequestSizeLimit(100 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 100 * 1024 * 1024)]
    public async Task<IActionResult> UploadImage(
        int id,
        [FromForm] IFormFile? file,
        CancellationToken cancellationToken)
    {
        var entity = await _context.КатегорииСайта
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (entity is null)
        {
            return NotFound(new { error = "Категория не найдена." });
        }

        MediaFileInfo info;

        try
        {
            info = await _media.SaveAsync(file, id, "categories", cancellationToken);
        }
        catch (MediaValidationException exception)
        {
            return StatusCode(exception.StatusCode, new { error = exception.Message });
        }

        var oldPath = entity.ОбложкаПуть;
        entity.ОбложкаПуть = info.RelativePath;

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            _media.Delete(info.RelativePath);
            throw;
        }

        _media.Delete(oldPath);

        return Ok(new { url = _media.GetPublicUrl(info.RelativePath) });
    }

    /// <summary>Удалить обложку категории и файл.</summary>
    [HttpDelete("{id:int}/image")]
    public async Task<IActionResult> DeleteImage(int id, CancellationToken cancellationToken)
    {
        var entity = await _context.КатегорииСайта
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (entity is null)
        {
            return NotFound(new { error = "Категория не найдена." });
        }

        var path = entity.ОбложкаПуть;

        if (path is null)
        {
            return NoContent();
        }

        entity.ОбложкаПуть = null;
        await _context.SaveChangesAsync(cancellationToken);
        _media.Delete(path);

        return NoContent();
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

        var baseSlug = SlugGenerator.Generate(title, MaxSlugLength);

        var slug = await SuggestUniqueSlugAsync(
            string.IsNullOrWhiteSpace(baseSlug) ? "category" : baseSlug,
            excludeId,
            cancellationToken);

        return Ok(new { slug });
    }

    private async Task<IReadOnlyList<КатегорияСайтаDto>> BuildListAsync(
        CancellationToken cancellationToken)
    {
        var categories = await _context.КатегорииСайта
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (categories.Count == 0)
        {
            return [];
        }

        var groupNames = await _context.ГруппыНоменклатуры
            .AsNoTracking()
            .ToDictionaryAsync(
                group => group.Id,
                group => group.Название,
                cancellationToken);

        var productRows = await (
                from nomenclature in _context.Номенклатуры.AsNoTracking()
                join overlay in _context.ТоварыВитрины.AsNoTracking()
                    on nomenclature.Id equals overlay.НоменклатураId
                join defaultCategory in _context.КатегорииСайта.AsNoTracking()
                    on nomenclature.ГруппаId equals defaultCategory.СкладскаяГруппаId
                    into defaultCategories
                from defaultCategory in defaultCategories.DefaultIfEmpty()
                select new
                {
                    nomenclature.Id,
                    EffectiveId = overlay.КатегорияСайтаId
                        ?? (defaultCategory == null ? (int?)null : defaultCategory.Id),
                })
            .ToListAsync(cancellationToken);

        var directCounts = productRows
            .Where(row => row.EffectiveId.HasValue)
            .GroupBy(row => row.EffectiveId!.Value)
            .ToDictionary(group => group.Key, group => group.Count());

        const int rootKey = 0;
        var byParent = categories
            .GroupBy(category => category.РодительId ?? rootKey)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(category => category.Порядок)
                    .ThenBy(category => category.Название)
                    .ThenBy(category => category.Id)
                    .ToList());

        int CountSubtree(int categoryId)
        {
            var count = directCounts.GetValueOrDefault(categoryId);

            if (byParent.TryGetValue(categoryId, out var children))
            {
                count += children.Sum(child => CountSubtree(child.Id));
            }

            return count;
        }

        КатегорияСайтаDto ToDto(КатегорияСайта category, int level) => new()
        {
            Id = category.Id,
            РодительId = category.РодительId,
            Название = category.Название,
            Slug = category.Slug,
            ОбложкаУрл = string.IsNullOrWhiteSpace(category.ОбложкаПуть)
                ? null
                : _media.GetPublicUrl(category.ОбложкаПуть),
            Порядок = category.Порядок,
            Показывать = category.Показывать,
            СкладскаяГруппаId = category.СкладскаяГруппаId,
            СкладскаяГруппа = category.СкладскаяГруппаId is int groupId
                && groupNames.TryGetValue(groupId, out var groupName)
                    ? groupName
                    : null,
            MetaTitle = category.MetaTitle,
            MetaDescription = category.MetaDescription,
            КоличествоТоваров = CountSubtree(category.Id),
            КоличествоДетей = byParent.TryGetValue(category.Id, out var children)
                ? children.Count
                : 0,
            Уровень = level,
        };

        var result = new List<КатегорияСайтаDto>(categories.Count);
        var visited = new HashSet<int>();

        void AppendChildren(int parentId, int level)
        {
            if (!byParent.TryGetValue(parentId, out var children))
            {
                return;
            }

            foreach (var child in children)
            {
                if (!visited.Add(child.Id))
                {
                    continue;
                }

                result.Add(ToDto(child, level));
                AppendChildren(child.Id, level + 1);
            }
        }

        AppendChildren(rootKey, 0);

        // «Осиротевшие» узлы (родитель удалён в обход API) показываем корнями.
        foreach (var category in categories
                     .OrderBy(item => item.Порядок)
                     .ThenBy(item => item.Название)
                     .ThenBy(item => item.Id))
        {
            if (!visited.Add(category.Id))
            {
                continue;
            }

            result.Add(ToDto(category, 0));
            AppendChildren(category.Id, 1);
        }

        return result;
    }

    private async Task<КатегорияСайтаDto?> GetDtoAsync(
        int id,
        CancellationToken cancellationToken)
    {
        var categories = await BuildListAsync(cancellationToken);
        return categories.FirstOrDefault(item => item.Id == id);
    }

    private async Task<ValidationResult?> ValidateAsync(
        ИзменитьКатегориюСайтаDto request,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var name = request.Название?.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            return BadRequest("Название категории обязательно.");
        }

        if (name.Length > MaxNameLength)
        {
            return BadRequest($"Название длиннее {MaxNameLength} символов.");
        }

        if (request.MetaTitle?.Trim().Length > MaxMetaTitleLength)
        {
            return BadRequest($"MetaTitle длиннее {MaxMetaTitleLength} символов.");
        }

        if (request.MetaDescription?.Trim().Length > MaxMetaDescriptionLength)
        {
            return BadRequest(
                $"MetaDescription длиннее {MaxMetaDescriptionLength} символов.");
        }

        if (request.РодительId is int parentId)
        {
            if (excludeId == parentId)
            {
                return BadRequest("Категория не может быть родителем самой себе.");
            }

            if (!await _context.КатегорииСайта
                    .AnyAsync(item => item.Id == parentId, cancellationToken))
            {
                return BadRequest("Родительская категория не найдена.");
            }

            if (excludeId is int id
                && await IsDescendantAsync(id, parentId, cancellationToken))
            {
                return BadRequest("Нельзя переместить категорию внутрь её подкатегории.");
            }
        }

        if (request.СкладскаяГруппаId is int groupId)
        {
            if (!await _context.ГруппыНоменклатуры
                    .AnyAsync(group => group.Id == groupId, cancellationToken))
            {
                return BadRequest("Складская группа не найдена.");
            }

            var conflict = await _context.КатегорииСайта
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.СкладскаяГруппаId == groupId
                        && (excludeId == null || item.Id != excludeId),
                    cancellationToken);

            if (conflict is not null)
            {
                return Conflict(
                    $"Складская группа уже привязана к категории «{conflict.Название}».");
            }
        }

        return null;
    }

    private static ValidationResult BadRequest(string error) =>
        new(error, StatusCodes.Status400BadRequest);

    private static ValidationResult Conflict(string error) =>
        new(error, StatusCodes.Status409Conflict);

    private async Task<bool> IsDescendantAsync(
        int categoryId,
        int candidateParentId,
        CancellationToken cancellationToken)
    {
        var parents = await _context.КатегорииСайта
            .AsNoTracking()
            .Select(item => new { item.Id, item.РодительId })
            .ToDictionaryAsync(item => item.Id, item => item.РодительId, cancellationToken);

        int? current = candidateParentId;

        for (var depth = 0; current is int parentId && depth < MaxDepth; depth++)
        {
            if (parentId == categoryId)
            {
                return true;
            }

            current = parents.TryGetValue(parentId, out var next) ? next : null;
        }

        return false;
    }

    private async Task<string> SuggestUniqueSlugAsync(
        string baseSlug,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var root = string.IsNullOrWhiteSpace(baseSlug) ? "category" : baseSlug;
        var slug = root;
        var suffix = 2;

        while (await _context.КатегорииСайта
                   .AsNoTracking()
                   .AnyAsync(
                       item => item.Slug == slug
                           && (excludeId == null || item.Id != excludeId),
                       cancellationToken))
        {
            var candidate = $"{root}-{suffix++}";

            if (candidate.Length > MaxSlugLength)
            {
                candidate = candidate[..MaxSlugLength].TrimEnd('-');
            }

            slug = candidate;
        }

        return slug;
    }

    private async Task<int> NextOrderAsync(
        int? parentId,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var siblings = await _context.КатегорииСайта
            .AsNoTracking()
            .Where(item => item.РодительId == parentId
                && (excludeId == null || item.Id != excludeId))
            .ToListAsync(cancellationToken);

        return siblings.Count == 0 ? 0 : siblings.Max(item => item.Порядок) + 1;
    }

    private async Task NormalizeSiblingsAsync(
        int? parentId,
        CancellationToken cancellationToken)
    {
        var siblings = await _context.КатегорииСайта
            .Where(item => item.РодительId == parentId)
            .OrderBy(item => item.Порядок)
            .ThenBy(item => item.Название)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

        for (var position = 0; position < siblings.Count; position++)
        {
            if (siblings[position].Порядок != position)
            {
                siblings[position].Порядок = position;
            }
        }
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        PostgresErrors.IsUniqueViolation(exception);

    private sealed record ValidationResult(string Error, int StatusCode);
}

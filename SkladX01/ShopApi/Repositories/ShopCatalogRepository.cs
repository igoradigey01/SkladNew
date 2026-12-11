using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using ShopApi.Dtos;
using ShopApi.Services;

namespace ShopApi.Repositories;

public class ShopCatalogRepository : IShopCatalogRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;
    private readonly MediaOptions _media;

    public ShopCatalogRepository(
        IConfiguration configuration,
        IOptions<MediaOptions> media)
    {
        _connectionString = configuration.GetConnectionString(ConnectionStringKey)
            ?? throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана. " +
                "Задайте её через dotnet user-secrets или переменные окружения.");

        _media = media.Value;
    }

    public async Task<КаталогСайтаDto> GetCategoryTreeAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(_connectionString);
        var categories = await LoadVisibleCategoryTreeAsync(connection, cancellationToken);

        return new КаталогСайтаDto
        {
            Категории = categories,
        };
    }

    public async Task<СтраницаКатегорииСайтаDto?> GetCategoryAsync(
        string slugOrId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slugOrId))
        {
            return null;
        }

        await using var connection = new SqlConnection(_connectionString);
        var rows = await LoadCategoryRowsAsync(connection, cancellationToken);
        var visibleIds = GetVisibleCategoryIds(rows);
        var value = slugOrId.Trim();

        var target = int.TryParse(value, out var id)
            ? rows.FirstOrDefault(row => row.Id == id)
            : rows.FirstOrDefault(
                row => string.Equals(row.Slug, value, StringComparison.OrdinalIgnoreCase));

        if (target is null || !visibleIds.Contains(target.Id))
        {
            return null;
        }

        var categories = await LoadVisibleCategoryTreeAsync(connection, cancellationToken);
        var category = FindCategory(categories, target.Id);

        return category is null
            ? null
            : new СтраницаКатегорииСайтаDto
            {
                Категория = category,
                ХлебныеКрошки = BuildBreadcrumbs(rows, target.Id),
            };
    }

    public async Task<IReadOnlyList<ТоварВитриныСписокDto>> GetProductsAsync(
        int? groupId,
        int? categoryId,
        string? q,
        int limit,
        int offset,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT n.[Id] AS Id,
                   t.[Slug] AS Slug,
                   COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название]) AS Название,
                   COALESCE(NULLIF(t.[КраткоеОписание], N''), n.[КраткоеНазвание]) AS КраткоеОписание,
                   n.[ЦенаПродажная] AS Цена,
                   n.[ГруппаId] AS ГруппаId,
                   g.[Название] AS Группа,
                   COALESCE(e.[Сокращение], e.[Название]) AS ЕдИзм,
                   COALESCE(f.[ОтносительныйПуть], w.[ОтносительныйПуть]) AS ФотоПуть
            FROM dbo.[Номенклатура] n
            JOIN dbo.[ТоварВитрины] t ON t.[НоменклатураId] = n.[Id]
            LEFT JOIN dbo.[ГруппаНоменклатуры] g ON g.[Id] = n.[ГруппаId]
            LEFT JOIN dbo.[КатегорииСайта] c ON c.[СкладскаяГруппаId] = n.[ГруппаId]
            LEFT JOIN dbo.[ЕдИзмерения] e ON e.[Id] = n.[БазоваяЕдИзмId]
            OUTER APPLY (
                SELECT TOP 1 photo.[ОтносительныйПуть]
                FROM dbo.[ФотоВитрины] photo
                WHERE photo.[НоменклатураId] = n.[Id]
                ORDER BY photo.[ЭтоГлавное] DESC, photo.[Порядок], photo.[Id]
            ) f
            OUTER APPLY (
                SELECT TOP 1 warehouse.[ОтносительныйПуть]
                FROM dbo.[ФотоНоменклатуры] warehouse
                WHERE warehouse.[НоменклатураId] = n.[Id]
            ) w
            WHERE n.[Активен] = 1
              AND n.[ПоказыватьВМагазине] = 1
              AND t.[Опубликован] = 1
              AND (@groupId IS NULL OR n.[ГруппаId] = @groupId)
              AND (@filterByCategory = 0
                   OR COALESCE(t.[КатегорияСайтаId], c.[Id]) IN @categoryIds)
              AND (@q IS NULL
                   OR COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название]) LIKE @like ESCAPE '\'
                   OR n.[Артикул] LIKE @like ESCAPE '\'
                   OR COALESCE(NULLIF(t.[КраткоеОписание], N''), n.[КраткоеНазвание]) LIKE @like ESCAPE '\')
            ORDER BY t.[Порядок],
                     COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название]),
                     n.[Id]
            OFFSET @offset ROWS FETCH NEXT @limit ROWS ONLY
            """;

        var text = string.IsNullOrWhiteSpace(q) ? null : q.Trim();

        await using var connection = new SqlConnection(_connectionString);

        var filterByCategory = false;
        var categoryIds = new[] { -1 };

        if (categoryId is int selectedCategoryId)
        {
            var categoryRows = await LoadCategoryRowsAsync(connection, cancellationToken);
            var visibleIds = GetVisibleCategoryIds(categoryRows);

            if (!visibleIds.Contains(selectedCategoryId))
            {
                return [];
            }

            var ids = new HashSet<int> { selectedCategoryId };
            var changed = true;

            while (changed)
            {
                changed = false;

                foreach (var row in categoryRows)
                {
                    if (visibleIds.Contains(row.Id)
                        && row.РодительId is int parentId
                        && ids.Contains(parentId)
                        && ids.Add(row.Id))
                    {
                        changed = true;
                    }
                }
            }

            categoryIds = ids.ToArray();
            filterByCategory = true;
        }

        var rows = await connection.QueryAsync<СписокRow>(
            new CommandDefinition(
                sql,
                new
                {
                    limit = Math.Clamp(limit, 1, 200),
                    offset = Math.Max(offset, 0),
                    groupId,
                    filterByCategory,
                    categoryIds,
                    q = text,
                    like = text is null ? null : $"%{EscapeLike(text)}%",
                },
                cancellationToken: cancellationToken));

        return rows.Select(row => new ТоварВитриныСписокDto
        {
            Id = row.Id,
            Slug = row.Slug,
            Название = row.Название,
            КраткоеОписание = row.КраткоеОписание,
            Цена = row.Цена,
            ГруппаId = row.ГруппаId,
            Группа = row.Группа,
            ЕдИзм = row.ЕдИзм,
            ЕстьФото = !string.IsNullOrWhiteSpace(row.ФотоПуть),
            ФотоУрл = string.IsNullOrWhiteSpace(row.ФотоПуть)
                ? null
                : _media.GetPublicUrl(row.ФотоПуть),
        }).ToList();
    }

    public async Task<ТоварВитриныDto?> GetProductAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT n.[Id] AS Id,
                   t.[Slug] AS Slug,
                   COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название]) AS Название,
                   COALESCE(NULLIF(t.[КраткоеОписание], N''), n.[КраткоеНазвание]) AS КраткоеОписание,
                   COALESCE(NULLIF(t.[ПолноеОписание], N''), n.[Описание]) AS ПолноеОписание,
                   COALESCE(NULLIF(t.[MetaTitle], N''),
                            COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название])) AS MetaTitle,
                   COALESCE(NULLIF(t.[SeoОписание], N''),
                            NULLIF(t.[КраткоеОписание], N''),
                            n.[КраткоеНазвание]) AS MetaDescription,
                   n.[ЦенаПродажная] AS Цена,
                   n.[ГруппаId] AS ГруппаId,
                   g.[Название] AS Группа,
                   COALESCE(e.[Сокращение], e.[Название]) AS ЕдИзм,
                   ty.[Название] AS Тип,
                   COALESCE(f.[ОтносительныйПуть], w.[ОтносительныйПуть]) AS ФотоПуть,
                   COALESCE(stock.[Остаток], 0) AS Остаток,
                   cat.[Id] AS КатегорияId,
                   cat.[Название] AS Категория,
                   cat.[Slug] AS КатегорияSlug
            FROM dbo.[Номенклатура] n
            JOIN dbo.[ТоварВитрины] t ON t.[НоменклатураId] = n.[Id]
            LEFT JOIN dbo.[ГруппаНоменклатуры] g ON g.[Id] = n.[ГруппаId]
            LEFT JOIN dbo.[ЕдИзмерения] e ON e.[Id] = n.[БазоваяЕдИзмId]
            LEFT JOIN dbo.[ТипНоменклатуры] ty ON ty.[Id] = n.[ТипId]
            OUTER APPLY (
                SELECT TOP 1 photo.[ОтносительныйПуть]
                FROM dbo.[ФотоВитрины] photo
                WHERE photo.[НоменклатураId] = n.[Id]
                ORDER BY photo.[ЭтоГлавное] DESC, photo.[Порядок], photo.[Id]
            ) f
            OUTER APPLY (
                SELECT TOP 1 warehouse.[ОтносительныйПуть]
                FROM dbo.[ФотоНоменклатуры] warehouse
                WHERE warehouse.[НоменклатураId] = n.[Id]
            ) w
            OUTER APPLY (
                SELECT TOP 1 c.[Id], c.[Название], c.[Slug]
                FROM dbo.[КатегорииСайта] c
                WHERE c.[Id] = t.[КатегорияСайтаId]
                   OR (t.[КатегорияСайтаId] IS NULL
                       AND c.[СкладскаяГруппаId] = n.[ГруппаId])
                ORDER BY CASE WHEN c.[Id] = t.[КатегорияСайтаId] THEN 0 ELSE 1 END
            ) cat
            OUTER APPLY (
                SELECT COALESCE(
                           (SELECT SUM(p.[Quantity])
                            FROM dbo.[Приход] p
                            WHERE p.[НоменклатураId] = n.[Id]), 0)
                     - COALESCE(
                           (SELECT SUM(r.[Quantity])
                            FROM dbo.[Расход] r
                            WHERE r.[НоменклатураId] = n.[Id]), 0) AS [Остаток]
            ) stock
            WHERE n.[Id] = @id
              AND n.[Активен] = 1
              AND n.[ПоказыватьВМагазине] = 1
              AND t.[Опубликован] = 1
            """;

        await using var connection = new SqlConnection(_connectionString);
        var row = await connection.QuerySingleOrDefaultAsync<ТоварRow>(
            new CommandDefinition(sql, new { id }, cancellationToken: cancellationToken));

        return row is null ? null : await BuildProductAsync(connection, row, cancellationToken);
    }

    public async Task<ТоварВитриныDto?> GetProductBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT n.[Id] AS Id,
                   t.[Slug] AS Slug,
                   COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название]) AS Название,
                   COALESCE(NULLIF(t.[КраткоеОписание], N''), n.[КраткоеНазвание]) AS КраткоеОписание,
                   COALESCE(NULLIF(t.[ПолноеОписание], N''), n.[Описание]) AS ПолноеОписание,
                   COALESCE(NULLIF(t.[MetaTitle], N''),
                            COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название])) AS MetaTitle,
                   COALESCE(NULLIF(t.[SeoОписание], N''),
                            NULLIF(t.[КраткоеОписание], N''),
                            n.[КраткоеНазвание]) AS MetaDescription,
                   n.[ЦенаПродажная] AS Цена,
                   n.[ГруппаId] AS ГруппаId,
                   g.[Название] AS Группа,
                   COALESCE(e.[Сокращение], e.[Название]) AS ЕдИзм,
                   ty.[Название] AS Тип,
                   COALESCE(f.[ОтносительныйПуть], w.[ОтносительныйПуть]) AS ФотоПуть,
                   COALESCE(stock.[Остаток], 0) AS Остаток,
                   cat.[Id] AS КатегорияId,
                   cat.[Название] AS Категория,
                   cat.[Slug] AS КатегорияSlug
            FROM dbo.[Номенклатура] n
            JOIN dbo.[ТоварВитрины] t ON t.[НоменклатураId] = n.[Id]
            LEFT JOIN dbo.[ГруппаНоменклатуры] g ON g.[Id] = n.[ГруппаId]
            LEFT JOIN dbo.[ЕдИзмерения] e ON e.[Id] = n.[БазоваяЕдИзмId]
            LEFT JOIN dbo.[ТипНоменклатуры] ty ON ty.[Id] = n.[ТипId]
            OUTER APPLY (
                SELECT TOP 1 photo.[ОтносительныйПуть]
                FROM dbo.[ФотоВитрины] photo
                WHERE photo.[НоменклатураId] = n.[Id]
                ORDER BY photo.[ЭтоГлавное] DESC, photo.[Порядок], photo.[Id]
            ) f
            OUTER APPLY (
                SELECT TOP 1 warehouse.[ОтносительныйПуть]
                FROM dbo.[ФотоНоменклатуры] warehouse
                WHERE warehouse.[НоменклатураId] = n.[Id]
            ) w
            OUTER APPLY (
                SELECT TOP 1 c.[Id], c.[Название], c.[Slug]
                FROM dbo.[КатегорииСайта] c
                WHERE c.[Id] = t.[КатегорияСайтаId]
                   OR (t.[КатегорияСайтаId] IS NULL
                       AND c.[СкладскаяГруппаId] = n.[ГруппаId])
                ORDER BY CASE WHEN c.[Id] = t.[КатегорияСайтаId] THEN 0 ELSE 1 END
            ) cat
            OUTER APPLY (
                SELECT COALESCE(
                           (SELECT SUM(p.[Quantity])
                            FROM dbo.[Приход] p
                            WHERE p.[НоменклатураId] = n.[Id]), 0)
                     - COALESCE(
                           (SELECT SUM(r.[Quantity])
                            FROM dbo.[Расход] r
                            WHERE r.[НоменклатураId] = n.[Id]), 0) AS [Остаток]
            ) stock
            WHERE t.[Slug] = @slug
              AND n.[Активен] = 1
              AND n.[ПоказыватьВМагазине] = 1
              AND t.[Опубликован] = 1
            """;

        await using var connection = new SqlConnection(_connectionString);
        var row = await connection.QuerySingleOrDefaultAsync<ТоварRow>(
            new CommandDefinition(sql, new { slug }, cancellationToken: cancellationToken));

        return row is null ? null : await BuildProductAsync(connection, row, cancellationToken);
    }

    public async Task<IReadOnlyList<ФотоСсылкаDto>> GetPhotosAsync(
        int nomenclatureId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(_connectionString);

        return await LoadPhotosAsync(connection, nomenclatureId, cancellationToken);
    }

    public async Task<IReadOnlyList<ПроверитьКорзинуТоварDto>> ValidateCartAsync(
        IReadOnlyList<ПроверитьКорзинуСтрокаDto> items,
        CancellationToken cancellationToken = default)
    {
        var requested = items
            .Where(item => item.ProductId > 0 && item.Quantity > 0)
            .GroupBy(item => item.ProductId)
            .Select(group => new
            {
                ProductId = group.Key,
                Quantity = Math.Clamp(group.Sum(item => item.Quantity), 1, 999),
            })
            .Take(50)
            .ToList();

        if (requested.Count == 0)
        {
            return [];
        }

        const string sql = """
            SELECT n.[Id] AS Id,
                   t.[Slug] AS Slug,
                   COALESCE(NULLIF(t.[НазваниеВитрины], N''), n.[Название]) AS Название,
                   n.[ЦенаПродажная] AS Цена,
                   ty.[Название] AS Тип,
                   COALESCE(f.[ОтносительныйПуть], w.[ОтносительныйПуть]) AS ФотоПуть,
                   COALESCE(stock.[Остаток], 0) AS Остаток
            FROM dbo.[Номенклатура] n
            JOIN dbo.[ТоварВитрины] t ON t.[НоменклатураId] = n.[Id]
            LEFT JOIN dbo.[ТипНоменклатуры] ty ON ty.[Id] = n.[ТипId]
            OUTER APPLY (
                SELECT TOP 1 photo.[ОтносительныйПуть]
                FROM dbo.[ФотоВитрины] photo
                WHERE photo.[НоменклатураId] = n.[Id]
                ORDER BY photo.[ЭтоГлавное] DESC, photo.[Порядок], photo.[Id]
            ) f
            OUTER APPLY (
                SELECT TOP 1 warehouse.[ОтносительныйПуть]
                FROM dbo.[ФотоНоменклатуры] warehouse
                WHERE warehouse.[НоменклатураId] = n.[Id]
            ) w
            OUTER APPLY (
                SELECT COALESCE(
                           (SELECT SUM(p.[Quantity])
                            FROM dbo.[Приход] p
                            WHERE p.[НоменклатураId] = n.[Id]), 0)
                     - COALESCE(
                           (SELECT SUM(r.[Quantity])
                            FROM dbo.[Расход] r
                            WHERE r.[НоменклатураId] = n.[Id]), 0) AS [Остаток]
            ) stock
            WHERE n.[Id] IN @ids
              AND n.[Активен] = 1
              AND n.[ПоказыватьВМагазине] = 1
              AND t.[Опубликован] = 1
            """;

        await using var connection = new SqlConnection(_connectionString);
        var rows = (await connection.QueryAsync<КорзинаRow>(
            new CommandDefinition(
                sql,
                new { ids = requested.Select(item => item.ProductId).ToArray() },
                cancellationToken: cancellationToken))).ToDictionary(row => row.Id);

        return requested.Select(item =>
        {
            if (!rows.TryGetValue(item.ProductId, out var row))
            {
                return new ПроверитьКорзинуТоварDto
                {
                    ProductId = item.ProductId,
                    ВНаличии = false,
                };
            }

            return new ПроверитьКорзинуТоварDto
            {
                ProductId = row.Id,
                Название = row.Название,
                Slug = row.Slug,
                Цена = row.Цена,
                ФотоУрл = string.IsNullOrWhiteSpace(row.ФотоПуть)
                    ? null
                    : _media.GetPublicUrl(row.ФотоПуть),
                Остаток = row.Остаток,
                ВНаличии = IsService(row.Тип) || row.Остаток >= item.Quantity,
            };
        }).ToList();
    }

    /// <summary>
    /// Плоский список видимых категорий → дерево. Счётчики товаров суммируются
    /// по поддеревьям.
    /// </summary>
    public static IReadOnlyList<КатегорияСайтаВитриныDto> BuildCategoryTree(
        IReadOnlyList<КатегорияСайтаВитриныDto> categories)
    {
        var byId = categories.ToDictionary(category => category.Id);
        var roots = new List<КатегорияСайтаВитриныDto>();

        foreach (var category in categories
                     .OrderBy(item => item.РодительId ?? 0)
                     .ThenBy(item => item.Порядок)
                     .ThenBy(item => item.Название)
                     .ThenBy(item => item.Id))
        {
            if (category.РодительId is int parentId
                && byId.TryGetValue(parentId, out var parent))
            {
                parent.Дети.Add(category);
            }
            else
            {
                roots.Add(category);
            }
        }

        foreach (var root in roots)
        {
            AggregateProductCount(root);
        }

        return roots;
    }

    private static int AggregateProductCount(КатегорияСайтаВитриныDto category)
    {
        var total = category.КоличествоТоваров;

        foreach (var child in category.Дети)
        {
            total += AggregateProductCount(child);
        }

        category.КоличествоТоваров = total;
        return total;
    }

    private async Task<IReadOnlyList<КатегорияСайтаВитриныDto>> LoadVisibleCategoryTreeAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        var rows = await LoadCategoryRowsAsync(connection, cancellationToken);
        var visibleIds = GetVisibleCategoryIds(rows);
        var counts = await LoadPublishedCountsAsync(connection, cancellationToken);

        var categories = rows
            .Where(row => visibleIds.Contains(row.Id))
            .Select(row => new КатегорияСайтаВитриныDto
            {
                Id = row.Id,
                РодительId = row.РодительId,
                Название = row.Название,
                Slug = row.Slug,
                ОбложкаУрл = string.IsNullOrWhiteSpace(row.ОбложкаПуть)
                    ? null
                    : _media.GetPublicUrl(row.ОбложкаПуть),
                Порядок = row.Порядок,
                КоличествоТоваров = counts.GetValueOrDefault(row.Id),
            })
            .ToList();

        return BuildCategoryTree(categories);
    }

    private static async Task<List<КатегорияРяд>> LoadCategoryRowsAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT [Id] AS Id,
                   [РодительId] AS РодительId,
                   [Название] AS Название,
                   [Slug] AS Slug,
                   [ОбложкаПуть] AS ОбложкаПуть,
                   [Порядок] AS Порядок,
                   [Показывать] AS Показывать
            FROM dbo.[КатегорииСайта]
            """;

        var rows = await connection.QueryAsync<КатегорияРяд>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return rows.ToList();
    }

    /// <summary>
    /// Видимость наследуется: категория видна, только если видимы все предки.
    /// </summary>
    private static HashSet<int> GetVisibleCategoryIds(IReadOnlyList<КатегорияРяд> rows)
    {
        var byId = rows.ToDictionary(row => row.Id);
        var visible = new HashSet<int>();
        var visiting = new HashSet<int>();

        bool IsVisible(int id)
        {
            if (visible.Contains(id))
            {
                return true;
            }

            if (!byId.TryGetValue(id, out var row) || !row.Показывать)
            {
                return false;
            }

            if (!visiting.Add(id))
            {
                return false;
            }

            var parentVisible = row.РодительId is not int parentId
                || IsVisible(parentId);

            visiting.Remove(id);

            if (parentVisible)
            {
                visible.Add(id);
            }

            return parentVisible;
        }

        foreach (var row in rows)
        {
            IsVisible(row.Id);
        }

        return visible;
    }

    private static async Task<Dictionary<int, int>> LoadPublishedCountsAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COALESCE(t.[КатегорияСайтаId], c.[Id]) AS КатегорияId,
                   COUNT(*) AS Количество
            FROM dbo.[Номенклатура] n
            JOIN dbo.[ТоварВитрины] t ON t.[НоменклатураId] = n.[Id]
            LEFT JOIN dbo.[КатегорииСайта] c ON c.[СкладскаяГруппаId] = n.[ГруппаId]
            WHERE n.[Активен] = 1
              AND n.[ПоказыватьВМагазине] = 1
              AND t.[Опубликован] = 1
            GROUP BY COALESCE(t.[КатегорияСайтаId], c.[Id])
            """;

        var rows = await connection.QueryAsync<КатегорияСчётчикРяд>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return rows
            .Where(row => row.КатегорияId.HasValue)
            .ToDictionary(row => row.КатегорияId!.Value, row => row.Количество);
    }

    private static КатегорияСайтаВитриныDto? FindCategory(
        IReadOnlyList<КатегорияСайтаВитриныDto> categories,
        int id)
    {
        foreach (var category in categories)
        {
            if (category.Id == id)
            {
                return category;
            }

            var found = FindCategory(category.Дети, id);

            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static IReadOnlyList<КатегорияСайтаХлебнаяКрошкаDto> BuildBreadcrumbs(
        IReadOnlyList<КатегорияРяд> rows,
        int id)
    {
        var byId = rows.ToDictionary(row => row.Id);
        var path = new List<КатегорияСайтаХлебнаяКрошкаDto>();
        int? current = id;

        for (var depth = 0; current is int currentId && depth < 100; depth++)
        {
            if (!byId.TryGetValue(currentId, out var row))
            {
                break;
            }

            path.Add(new КатегорияСайтаХлебнаяКрошкаDto
            {
                Id = row.Id,
                Название = row.Название,
                Slug = row.Slug,
            });

            current = row.РодительId;
        }

        path.Reverse();

        return path;
    }

    private async Task<ТоварВитриныDto> BuildProductAsync(
        SqlConnection connection,
        ТоварRow row,
        CancellationToken cancellationToken)
    {
        var photos = await LoadPhotosAsync(connection, row.Id, cancellationToken);
        var attributes = await LoadAttributesAsync(connection, row.Id, cancellationToken);

        return new ТоварВитриныDto
        {
            Id = row.Id,
            Slug = row.Slug,
            Название = row.Название,
            КраткоеОписание = row.КраткоеОписание,
            ПолноеОписание = row.ПолноеОписание,
            MetaTitle = row.MetaTitle,
            MetaDescription = row.MetaDescription,
            Цена = row.Цена,
            ГруппаId = row.ГруппаId,
            Группа = row.Группа,
            КатегорияId = row.КатегорияId,
            Категория = row.Категория,
            КатегорияSlug = row.КатегорияSlug,
            ЕдИзм = row.ЕдИзм,
            Остаток = row.Остаток,
            ВНаличии = IsService(row.Тип) || row.Остаток > 0,
            Фотографии = photos,
            Атрибуты = attributes,
        };
    }

    private async Task<IReadOnlyList<ФотоСсылкаDto>> LoadPhotosAsync(
        SqlConnection connection,
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        const string webshopSql = """
            SELECT [Id] AS Id,
                   [ОтносительныйПуть] AS ОтносительныйПуть,
                   [Alt] AS Alt,
                   [ЭтоГлавное] AS ЭтоГлавное,
                   [Порядок] AS Порядок
            FROM dbo.[ФотоВитрины]
            WHERE [НоменклатураId] = @id
            ORDER BY [ЭтоГлавное] DESC, [Порядок], [Id]
            """;

        const string warehouseSql = """
            SELECT [ОтносительныйПуть] AS ОтносительныйПуть,
                   [ОригинальноеИмя] AS ОригинальноеИмя
            FROM dbo.[ФотоНоменклатуры]
            WHERE [НоменклатураId] = @id
            """;

        var photos = (await connection.QueryAsync<ФотоРяд>(
            new CommandDefinition(
                webshopSql,
                new { id = nomenclatureId },
                cancellationToken: cancellationToken))).ToList();

        if (photos.Count > 0)
        {
            return photos.Select(photo => new ФотоСсылкаDto
            {
                Id = photo.Id,
                Url = _media.GetPublicUrl(photo.ОтносительныйПуть),
                Alt = photo.Alt,
                ЭтоГлавное = photo.ЭтоГлавное,
                Порядок = photo.Порядок,
            }).ToList();
        }

        var warehouse = await connection.QuerySingleOrDefaultAsync<СкладскоеФотоРяд>(
            new CommandDefinition(
                warehouseSql,
                new { id = nomenclatureId },
                cancellationToken: cancellationToken));

        if (warehouse is null || string.IsNullOrWhiteSpace(warehouse.ОтносительныйПуть))
        {
            return [];
        }

        return
        [
            new ФотоСсылкаDto
            {
                Id = null,
                Url = _media.GetPublicUrl(warehouse.ОтносительныйПуть),
                Alt = warehouse.ОригинальноеИмя,
                ЭтоГлавное = true,
                Порядок = 0,
            },
        ];
    }

    private static async Task<IReadOnlyList<АтрибутВитриныDto>> LoadAttributesAsync(
        SqlConnection connection,
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT a.[Название] AS Название,
                   v.[Значение] AS Значение,
                   v.[Порядок] AS Порядок
            FROM dbo.[ЗначениеВитринногоАтрибута] v
            JOIN dbo.[ВитринныйАтрибут] a ON a.[Id] = v.[АтрибутId]
            WHERE v.[НоменклатураId] = @id
            ORDER BY a.[Порядок], v.[Порядок], a.[Название]
            """;

        var rows = await connection.QueryAsync<АтрибутВитриныDto>(
            new CommandDefinition(sql, new { id = nomenclatureId }, cancellationToken: cancellationToken));

        return rows.ToList();
    }

    private static bool IsService(string? type) =>
        string.Equals(type, "Услуга", StringComparison.OrdinalIgnoreCase)
        || string.Equals(type, "Работа", StringComparison.OrdinalIgnoreCase);

    private static string EscapeLike(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_")
            .Replace("[", "\\[");

    private sealed class СписокRow
    {
        public int Id { get; set; }
        public string? Slug { get; set; }
        public string Название { get; set; } = null!;
        public string? КраткоеОписание { get; set; }
        public decimal? Цена { get; set; }
        public int? ГруппаId { get; set; }
        public string? Группа { get; set; }
        public string? ЕдИзм { get; set; }
        public string? ФотоПуть { get; set; }
    }

    private sealed class ТоварRow
    {
        public int Id { get; set; }
        public string? Slug { get; set; }
        public string Название { get; set; } = null!;
        public string? КраткоеОписание { get; set; }
        public string? ПолноеОписание { get; set; }
        public string? MetaTitle { get; set; }
        public string? MetaDescription { get; set; }
        public decimal? Цена { get; set; }
        public int? ГруппаId { get; set; }
        public string? Группа { get; set; }
        public int? КатегорияId { get; set; }
        public string? Категория { get; set; }
        public string? КатегорияSlug { get; set; }
        public string? ЕдИзм { get; set; }
        public string? Тип { get; set; }
        public string? ФотоПуть { get; set; }
        public decimal Остаток { get; set; }
    }

    private sealed class ФотоРяд
    {
        public int Id { get; set; }
        public string ОтносительныйПуть { get; set; } = null!;
        public string? Alt { get; set; }
        public bool ЭтоГлавное { get; set; }
        public int Порядок { get; set; }
    }

    private sealed class СкладскоеФотоРяд
    {
        public string ОтносительныйПуть { get; set; } = null!;
        public string? ОригинальноеИмя { get; set; }
    }

    private sealed class КорзинаRow
    {
        public int Id { get; set; }
        public string? Slug { get; set; }
        public string Название { get; set; } = null!;
        public decimal? Цена { get; set; }
        public string? Тип { get; set; }
        public string? ФотоПуть { get; set; }
        public decimal Остаток { get; set; }
    }

    private sealed class КатегорияРяд
    {
        public int Id { get; set; }
        public int? РодительId { get; set; }
        public string Название { get; set; } = null!;
        public string Slug { get; set; } = null!;
        public string? ОбложкаПуть { get; set; }
        public int Порядок { get; set; }
        public bool Показывать { get; set; }
    }

    private sealed class КатегорияСчётчикРяд
    {
        public int? КатегорияId { get; set; }
        public int Количество { get; set; }
    }
}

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

    public async Task<КаталогВитриныDto> GetCatalogAsync(
        CancellationToken cancellationToken = default)
    {
        const string groupsSql = """
            SELECT [Id] AS Id,
                   [Название] AS Название,
                   [РодительId] AS РодительId
            FROM dbo.[ГруппаНоменклатуры]
            WHERE [Активен] = 1
            ORDER BY [Название]
            """;

        await using var connection = new SqlConnection(_connectionString);

        var groups = (await connection.QueryAsync<ГруппаВитриныDto>(
            new CommandDefinition(groupsSql, cancellationToken: cancellationToken))).ToList();

        return new КаталогВитриныDto
        {
            Группы = BuildTree(groups),
        };
    }

    public async Task<IReadOnlyList<ТоварВитриныСписокDto>> GetProductsAsync(
        int? groupId,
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

        var rows = await connection.QueryAsync<СписокRow>(
            new CommandDefinition(
                sql,
                new
                {
                    limit = Math.Clamp(limit, 1, 200),
                    offset = Math.Max(offset, 0),
                    groupId,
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
                   COALESCE(stock.[Остаток], 0) AS Остаток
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
                   COALESCE(stock.[Остаток], 0) AS Остаток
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

    /// <summary>Плоский список групп → дерево (РодительId NULL — верхний уровень).</summary>
    public static IReadOnlyList<ГруппаВитриныDto> BuildTree(
        IReadOnlyList<ГруппаВитриныDto> groups)
    {
        var byId = groups.ToDictionary(group => group.Id);
        var roots = new List<ГруппаВитриныDto>();

        foreach (var group in groups)
        {
            if (group.РодительId is int parentId
                && byId.TryGetValue(parentId, out var parent))
            {
                parent.Дети.Add(group);
            }
            else
            {
                roots.Add(group);
            }
        }

        return roots;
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
}

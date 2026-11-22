using Dapper;
using Microsoft.Data.SqlClient;
using ShopApi.Dtos;
using ShopApi.Services;

namespace ShopApi.Repositories;

public class ShopCatalogRepository : IShopCatalogRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public ShopCatalogRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString(ConnectionStringKey)
            ?? throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана. " +
                "Задайте её через dotnet user-secrets или переменные окружения.");
    }

    public async Task<КаталогВитриныDto> GetCatalogAsync(
        CancellationToken cancellationToken = default)
    {
        const string groupsSql = """
            SELECT [Id] AS Id,
                   [Название] AS Название,
                   [РодительId] AS РодительId
            FROM dbo.[ГруппаНоменклатуры]
            ORDER BY [Название]
            """;

        const string categoriesSql = """
            SELECT [Id] AS Id,
                   [Название] AS Название
            FROM dbo.[КатегорияНоменклатуры]
            ORDER BY [Название]
            """;

        await using var connection = new SqlConnection(_connectionString);

        var groups = (await connection.QueryAsync<ГруппаВитриныDto>(
            new CommandDefinition(groupsSql, cancellationToken: cancellationToken))).ToList();

        var categories = (await connection.QueryAsync<КатегорияВитриныDto>(
            new CommandDefinition(categoriesSql, cancellationToken: cancellationToken))).ToList();

        return new КаталогВитриныDto
        {
            Группы = BuildTree(groups),
            Категории = categories,
        };
    }

    public async Task<IReadOnlyList<ТоварВитриныDto>> GetProductsAsync(
        int? categoryId,
        int? groupId,
        string? q,
        int limit,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP (@limit)
                   n.[Id] AS Id,
                   n.[Название] AS Название,
                   n.[КраткоеНазвание] AS КраткоеНазвание,
                   n.[Артикул] AS Артикул,
                   n.[Описание] AS Описание,
                   n.[ЦенаПродажная] AS Цена,
                   n.[КатегорияId] AS КатегорияId,
                   n.[ГруппаId] AS ГруппаId,
                   k.[Название] AS Категория,
                   g.[Название] AS Группа,
                   COALESCE(e.[Сокращение], e.[Название]) AS ЕдИзм,
                   t.[SeoОписание] AS SeoОписание,
                   t.[Наценка] AS Наценка,
                   COALESCE(t.[Порядок], 0) AS Порядок,
                   CAST(CASE WHEN n.[Фото] IS NULL THEN 0 ELSE 1 END AS bit) AS ЕстьФото
            FROM dbo.[Номенклатура] n
            LEFT JOIN dbo.[КатегорияНоменклатуры] k ON k.[Id] = n.[КатегорияId]
            LEFT JOIN dbo.[ГруппаНоменклатуры] g ON g.[Id] = n.[ГруппаId]
            LEFT JOIN dbo.[ЕдИзмерения] e ON e.[Id] = n.[БазоваяЕдИзмId]
            LEFT JOIN dbo.[ТоварВитрины] t ON t.[НоменклатураId] = n.[Id]
            WHERE n.[Активен] = 1
              AND n.[ПоказыватьВМагазине] = 1
              AND (@categoryId IS NULL OR n.[КатегорияId] = @categoryId)
              AND (@groupId IS NULL OR n.[ГруппаId] = @groupId)
              AND (@q IS NULL
                   OR n.[Название] LIKE @like
                   OR n.[Артикул] LIKE @like)
            ORDER BY COALESCE(t.[Порядок], 0), n.[Название]
            """;

        var text = string.IsNullOrWhiteSpace(q) ? null : q.Trim();

        await using var connection = new SqlConnection(_connectionString);
        var rows = await connection.QueryAsync<ТоварВитриныDto>(
            new CommandDefinition(
                sql,
                new
                {
                    limit = Math.Clamp(limit, 1, 200),
                    categoryId,
                    groupId,
                    q = text,
                    like = text is null ? null : $"%{EscapeLike(text)}%",
                },
                cancellationToken: cancellationToken));

        return WithPhotoUrl(rows);
    }

    public async Task<ТоварВитриныDto?> GetProductAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT n.[Id] AS Id,
                   n.[Название] AS Название,
                   n.[КраткоеНазвание] AS КраткоеНазвание,
                   n.[Артикул] AS Артикул,
                   n.[Описание] AS Описание,
                   n.[ЦенаПродажная] AS Цена,
                   n.[КатегорияId] AS КатегорияId,
                   n.[ГруппаId] AS ГруппаId,
                   k.[Название] AS Категория,
                   g.[Название] AS Группа,
                   COALESCE(e.[Сокращение], e.[Название]) AS ЕдИзм,
                   t.[SeoОписание] AS SeoОписание,
                   t.[Наценка] AS Наценка,
                   COALESCE(t.[Порядок], 0) AS Порядок,
                   CAST(CASE WHEN n.[Фото] IS NULL THEN 0 ELSE 1 END AS bit) AS ЕстьФото
            FROM dbo.[Номенклатура] n
            LEFT JOIN dbo.[КатегорияНоменклатуры] k ON k.[Id] = n.[КатегорияId]
            LEFT JOIN dbo.[ГруппаНоменклатуры] g ON g.[Id] = n.[ГруппаId]
            LEFT JOIN dbo.[ЕдИзмерения] e ON e.[Id] = n.[БазоваяЕдИзмId]
            LEFT JOIN dbo.[ТоварВитрины] t ON t.[НоменклатураId] = n.[Id]
            WHERE n.[Id] = @id
              AND n.[Активен] = 1
              AND n.[ПоказыватьВМагазине] = 1
            """;

        await using var connection = new SqlConnection(_connectionString);
        var item = await connection.QuerySingleOrDefaultAsync<ТоварВитриныDto>(
            new CommandDefinition(sql, new { id }, cancellationToken: cancellationToken));

        if (item is null)
        {
            return null;
        }

        item.ФотоУрл = PhotoUrl(item);
        return item;
    }

    public async Task<IReadOnlyList<ФотоСсылкаDto>> GetPhotosAsync(
        int nomenclatureId,
        CancellationToken cancellationToken = default)
    {
        const string photosSql = """
            SELECT [Id] AS Id,
                   [Порядок] AS Порядок
            FROM dbo.[ФотоВитрины]
            WHERE [НоменклатураId] = @id
            ORDER BY [Порядок], [Id]
            """;

        const string primarySql = """
            SELECT CAST(CASE WHEN [Фото] IS NULL THEN 0 ELSE 1 END AS bit)
            FROM dbo.[Номенклатура]
            WHERE [Id] = @id
              AND [Активен] = 1
              AND [ПоказыватьВМагазине] = 1
            """;

        await using var connection = new SqlConnection(_connectionString);

        var photos = (await connection.QueryAsync<ФотоВитриныМетаDto>(
            new CommandDefinition(
                photosSql,
                new { id = nomenclatureId },
                cancellationToken: cancellationToken))).ToList();

        var hasPrimary = await connection.QuerySingleOrDefaultAsync<bool?>(
            new CommandDefinition(
                primarySql,
                new { id = nomenclatureId },
                cancellationToken: cancellationToken));

        return ShopPhotoLinks.Build(nomenclatureId, photos, hasPrimary ?? false);
    }

    public async Task<byte[]?> GetWebshopPhotoAsync(
        int photoId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT [Данные]
            FROM dbo.[ФотоВитрины]
            WHERE [Id] = @photoId
            """;

        await using var connection = new SqlConnection(_connectionString);

        return await connection.QuerySingleOrDefaultAsync<byte[]>(
            new CommandDefinition(
                sql,
                new { photoId },
                cancellationToken: cancellationToken));
    }

    public async Task<byte[]?> GetPhotoAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT [Фото]
            FROM dbo.[Номенклатура]
            WHERE [Id] = @id
              AND [Активен] = 1
              AND [ПоказыватьВМагазине] = 1
            """;

        await using var connection = new SqlConnection(_connectionString);

        return await connection.QuerySingleOrDefaultAsync<byte[]>(
            new CommandDefinition(sql, new { id }, cancellationToken: cancellationToken));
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

    private static List<ТоварВитриныDto> WithPhotoUrl(IEnumerable<ТоварВитриныDto> items)
    {
        var list = items.ToList();

        foreach (var item in list)
        {
            item.ФотоУрл = PhotoUrl(item);
        }

        return list;
    }

    private static string? PhotoUrl(ТоварВитриныDto item) =>
        item.ЕстьФото ? $"/api/shop/products/{item.Id}/photo" : null;

    private static string EscapeLike(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_")
            .Replace("[", "\\[");
}

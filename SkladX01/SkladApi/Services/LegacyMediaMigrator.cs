using Dapper;
using Microsoft.Data.SqlClient;
using SkladDB.Data;

namespace SkladApi.Services;

/// <summary>
/// Одноразовый перенос старых BLOB-фото (ФотоВитрины.Данные и Номенклатура.Фото)
/// в файловое хранилище. Запуск: dotnet run --project SkladApi -- --migrate-media.
/// Повторный запуск безопасен: уже перенесённые строки пропускаются.
/// </summary>
public sealed class LegacyMediaMigrator
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;
    private readonly MediaStorage _media;
    private readonly ILogger<LegacyMediaMigrator> _logger;

    public LegacyMediaMigrator(
        IConfiguration configuration,
        MediaStorage media,
        ILogger<LegacyMediaMigrator> logger)
    {
        _connectionString = configuration.GetConnectionString(ConnectionStringKey)
            ?? throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана.");
        _media = media;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var webshop = await ColumnExistsAsync(
            connection, "ФотоВитрины", "Данные", cancellationToken)
            ? await MigrateWebshopPhotosAsync(connection, cancellationToken)
            : 0;

        var warehouse = await ColumnExistsAsync(
            connection, "Номенклатура", "Фото", cancellationToken)
            ? await MigrateWarehousePhotosAsync(connection, cancellationToken)
            : 0;

        await EnsureMainPhotosAsync(connection, cancellationToken);

        _logger.LogInformation(
            "Миграция фото завершена: витрина {Webshop}, склад {Warehouse}.",
            webshop,
            warehouse);
    }

    private async Task<int> MigrateWebshopPhotosAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT [Id] AS Id,
                   [НоменклатураId] AS НоменклатураId,
                   [Данные] AS Данные
            FROM dbo.[ФотоВитрины]
            WHERE [Данные] IS NOT NULL
              AND ([ОтносительныйПуть] IS NULL OR [ОтносительныйПуть] = N'')
            ORDER BY [НоменклатураId], [Порядок], [Id]
            """;

        const string updateSql = """
            UPDATE dbo.[ФотоВитрины]
            SET [ОтносительныйПуть] = @path,
                [ОригинальноеИмя] = @name,
                [ContentType] = @contentType,
                [Alt] = COALESCE([Alt], @alt),
                [ДатаИзменения] = GETDATE()
            WHERE [Id] = @id
            """;

        var rows = (await connection.QueryAsync<WebshopRow>(
            new CommandDefinition(selectSql, cancellationToken: cancellationToken))).ToList();
        var migrated = 0;

        foreach (var row in rows)
        {
            try
            {
                var name = $"photo-{row.Id}";
                var info = await _media.SaveBytesAsync(
                    row.Данные!,
                    name,
                    row.НоменклатураId,
                    "products",
                    cancellationToken);

                await connection.ExecuteAsync(new CommandDefinition(
                    updateSql,
                    new
                    {
                        id = row.Id,
                        path = info.RelativePath,
                        name = info.OriginalName,
                        contentType = info.ContentType,
                        alt = Path.GetFileNameWithoutExtension(info.OriginalName),
                    },
                    cancellationToken: cancellationToken));

                migrated++;
            }
            catch (MediaValidationException exception)
            {
                _logger.LogWarning(
                    "Фото витрины Id={Id} не перенесено: {Error}",
                    row.Id,
                    exception.Message);
            }
        }

        return migrated;
    }

    private async Task<int> MigrateWarehousePhotosAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
            SELECT n.[Id] AS Id,
                   n.[Название] AS Название,
                   n.[Фото] AS Фото
            FROM dbo.[Номенклатура] n
            LEFT JOIN dbo.[ФотоНоменклатуры] f ON f.[НоменклатураId] = n.[Id]
            WHERE n.[Фото] IS NOT NULL
              AND f.[НоменклатураId] IS NULL
            ORDER BY n.[Id]
            """;

        const string insertSql = """
            INSERT INTO dbo.[ФотоНоменклатуры]
                ([НоменклатураId], [ОтносительныйПуть], [ОригинальноеИмя], [ContentType])
            VALUES (@id, @path, @name, @contentType)
            """;

        var rows = (await connection.QueryAsync<NomenclaturePhotoRow>(
            new CommandDefinition(selectSql, cancellationToken: cancellationToken))).ToList();
        var migrated = 0;

        foreach (var row in rows)
        {
            try
            {
                var name = $"warehouse-{row.Id}";
                var info = await _media.SaveBytesAsync(
                    row.Фото!,
                    name,
                    row.Id,
                    "warehouse",
                    cancellationToken);

                await connection.ExecuteAsync(new CommandDefinition(
                    insertSql,
                    new
                    {
                        id = row.Id,
                        path = info.RelativePath,
                        name = info.OriginalName,
                        contentType = info.ContentType,
                    },
                    cancellationToken: cancellationToken));

                migrated++;
            }
            catch (MediaValidationException exception)
            {
                _logger.LogWarning(
                    "Складское фото номенклатуры Id={Id} не перенесено: {Error}",
                    row.Id,
                    exception.Message);
            }
        }

        return migrated;
    }

    private static async Task EnsureMainPhotosAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            ;WITH ranked AS (
                SELECT [Id],
                       ROW_NUMBER() OVER (
                           PARTITION BY [НоменклатураId]
                           ORDER BY [Порядок], [Id]) AS rn
                FROM dbo.[ФотоВитрины]
                WHERE [ЭтоГлавное] = 0
            )
            UPDATE f
            SET f.[ЭтоГлавное] = 1
            FROM dbo.[ФотоВитрины] f
            JOIN ranked r ON r.[Id] = f.[Id]
            WHERE r.rn = 1
              AND NOT EXISTS (
                  SELECT 1
                  FROM dbo.[ФотоВитрины] m
                  WHERE m.[НоменклатураId] = f.[НоменклатураId]
                    AND m.[ЭтоГлавное] = 1);
            """;

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            cancellationToken: cancellationToken));
    }

    private static async Task<bool> ColumnExistsAsync(
        SqlConnection connection,
        string table,
        string column,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT CASE WHEN EXISTS (
                SELECT 1
                FROM sys.columns
                WHERE object_id = OBJECT_ID(@table)
                  AND name = @column
            ) THEN 1 ELSE 0 END
            """;

        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            sql,
            new { table = $"dbo.{table}", column },
            cancellationToken: cancellationToken)) == 1;
    }

    private sealed class WebshopRow
    {
        public int Id { get; set; }
        public int НоменклатураId { get; set; }
        public byte[]? Данные { get; set; }
    }

    private sealed class NomenclaturePhotoRow
    {
        public int Id { get; set; }
        public string Название { get; set; } = null!;
        public byte[]? Фото { get; set; }
    }
}

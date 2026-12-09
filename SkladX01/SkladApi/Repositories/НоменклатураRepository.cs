using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using SkladApi.Dtos;
using SkladApi.Services;

namespace SkladApi.Repositories;

public class НоменклатураRepository : IНоменклатураRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;
    private readonly IOptionsMonitor<EmbeddingSettings> _embeddings;

    public НоменклатураRepository(
        IConfiguration configuration,
        IOptionsMonitor<EmbeddingSettings> embeddings)
    {
        _embeddings = embeddings;
        _connectionString = configuration.GetConnectionString(ConnectionStringKey)
            ?? throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана. " +
                "Задайте её через dotnet user-secrets или переменные окружения.");

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана. " +
                "Задайте её через dotnet user-secrets или переменные окружения.");
        }
    }

    /// <summary>Ожидаемый размер вектора в байтах: bge-m3 1024 × 4 = 4096.</summary>
    private int ExpectedVectorBytes =>
        Math.Clamp(_embeddings.CurrentValue.Dimensions * sizeof(float), 1024, 8000);

    public async Task<IReadOnlyList<НоменклатураDto>> GetActiveAsync()
    {
        const string sql = """
            SELECT [Id] AS Id,
                   [Название] AS Название,
                   [Артикул] AS Артикул,
                   [ПоказыватьВМагазине] AS ПоказыватьВМагазине
            FROM dbo.[Номенклатура]
            WHERE [Активен] = 1
            ORDER BY [Название]
            """;

        await using var connection = new SqlConnection(_connectionString);
        var products = await connection.QueryAsync<НоменклатураDto>(sql);

        return products.ToList();
    }

    public async Task EnsureVectorColumnAsync()
    {
        var bytes = ExpectedVectorBytes;

        // bytes — целое из конфигурации, ограничено Math.Clamp; подстановка в DDL безопасна.
        var sql = $"""
            IF COL_LENGTH('dbo.Номенклатура', 'Вектор') IS NULL
                ALTER TABLE dbo.[Номенклатура] ADD [Вектор] varbinary({bytes}) NULL;
            ELSE IF (SELECT [max_length]
                     FROM sys.columns
                     WHERE [object_id] = OBJECT_ID('dbo.Номенклатура')
                       AND [name] = 'Вектор') < {bytes}
                ALTER TABLE dbo.[Номенклатура] ALTER COLUMN [Вектор] varbinary({bytes}) NULL;
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync(sql);
    }

    public async Task<IReadOnlyList<НоменклатураВекторDto>> GetWithoutVectorAsync()
    {
        const string sql = """
            SELECT [Id] AS Id, [Название] AS Название
            FROM dbo.[Номенклатура]
            WHERE [Активен] = 1
              AND ([Вектор] IS NULL OR DATALENGTH([Вектор]) <> @bytes)
            ORDER BY [Id]
            """;

        await using var connection = new SqlConnection(_connectionString);
        var rows = await connection.QueryAsync<НоменклатураВекторDto>(
            sql, new { bytes = ExpectedVectorBytes });

        return rows.ToList();
    }

    public async Task<IReadOnlyList<НоменклатураВекторDto>> GetWithVectorAsync()
    {
        const string sql = """
            SELECT [Id] AS Id, [Название] AS Название,
                   [ЦенаПродажная] AS ЦенаПродажная, [Вектор] AS Вектор
            FROM dbo.[Номенклатура]
            WHERE [Активен] = 1
              AND [Вектор] IS NOT NULL
              AND DATALENGTH([Вектор]) = @bytes
            ORDER BY [Id]
            """;

        await using var connection = new SqlConnection(_connectionString);
        var rows = await connection.QueryAsync<НоменклатураВекторDto>(
            sql, new { bytes = ExpectedVectorBytes });

        return rows.ToList();
    }

    public async Task<(int Total, int WithVector)> GetVectorStatsAsync()
    {
        const string sql = """
            SELECT COUNT(*) AS Total,
                   ISNULL(SUM(CASE WHEN DATALENGTH([Вектор]) = @bytes THEN 1 ELSE 0 END), 0) AS WithVector
            FROM dbo.[Номенклатура]
            WHERE [Активен] = 1
            """;

        await using var connection = new SqlConnection(_connectionString);
        var row = await connection.QuerySingleAsync<ВекторСтатистика>(
            sql, new { bytes = ExpectedVectorBytes });

        return (row.Total, row.WithVector);
    }

    public async Task UpdateVectorAsync(int id, byte[] vector)
    {
        const string sql = """
            UPDATE dbo.[Номенклатура] SET [Вектор] = @vector WHERE [Id] = @id
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync(sql, new { id, vector });
    }

    public async Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAsync(
        string query, int limit)
    {
        const string sql = """
            SELECT TOP (@limit)
                   n.[Id]              AS Id,
                   n.[Код]             AS Код,
                   n.[Артикул]         AS Артикул,
                   n.[Название]        AS Название,
                   e.[Сокращение]      AS ЕдИзм,
                   n.[ЦенаЗакупочная]  AS ЦенаЗакупочная,
                   n.[ЦенаПродажная]   AS ЦенаПродажная
            FROM dbo.[Номенклатура] AS n
            LEFT JOIN dbo.[ЕдИзмерения] AS e ON e.[Id] = n.[БазоваяЕдИзмId]
            WHERE n.[Активен] = 1
              AND (n.[Код] LIKE @prefix ESCAPE '\'
                   OR n.[Артикул] LIKE @contains ESCAPE '\'
                   OR n.[Название] LIKE @contains ESCAPE '\')
            ORDER BY n.[Название]
            """;

        var escaped = EscapeLike(query.Trim());

        await using var connection = new SqlConnection(_connectionString);
        var rows = await connection.QueryAsync<НоменклатураQuickDto>(sql, new
        {
            limit = Math.Clamp(limit, 1, 50),
            prefix = $"{escaped}%",
            contains = $"%{escaped}%",
        });

        return rows.ToList();
    }

    /// <summary>
    /// Поиск по каждому слову отдельно: распознанная строка «Шайба цинк 10
    /// ГОСТ 11371-78» не находится целиком, но находится по «шайб» и «цинк».
    /// «ё» в названии приравнивается к «е», чтобы «плен» находил «Плёнка».
    /// </summary>
    public async Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAnyAsync(
        IReadOnlyList<string> terms, int limit)
    {
        if (terms.Count == 0)
        {
            return [];
        }

        const string sql = """
            SELECT TOP (@limit)
                   n.[Id]              AS Id,
                   n.[Код]             AS Код,
                   n.[Артикул]         AS Артикул,
                   n.[Название]        AS Название,
                   e.[Сокращение]      AS ЕдИзм,
                   n.[ЦенаЗакупочная]  AS ЦенаЗакупочная,
                   n.[ЦенаПродажная]   AS ЦенаПродажная
            FROM dbo.[Номенклатура] AS n
            LEFT JOIN dbo.[ЕдИзмерения] AS e ON e.[Id] = n.[БазоваяЕдИзмId]
            WHERE n.[Активен] = 1
              AND (n.[Код] LIKE @contains ESCAPE '\'
                   OR n.[Артикул] LIKE @contains ESCAPE '\'
                   OR REPLACE(REPLACE(n.[Название], 'ё', 'е'), 'Ё', 'Е')
                      LIKE @contains ESCAPE '\')
            ORDER BY n.[Название]
            """;

        var found = new Dictionary<int, НоменклатураQuickDto>();
        var perTerm = Math.Clamp(limit * 10, 20, 100);

        await using var connection = new SqlConnection(_connectionString);

        foreach (var term in terms.Take(8))
        {
            var rows = await connection.QueryAsync<НоменклатураQuickDto>(sql, new
            {
                limit = perTerm,
                contains = $"%{EscapeLike(term)}%",
            });

            foreach (var row in rows)
            {
                found.TryAdd(row.Id, row);
            }
        }

        return found.Values.ToList();
    }

    public async Task<string> GetNextCodeAsync()
    {
        const string sql = """
            SELECT MAX(TRY_CAST(SUBSTRING([Код], 4, 32) AS int))
            FROM dbo.[Номенклатура]
            WHERE [Код] LIKE 'НМ-%'
            """;

        await using var connection = new SqlConnection(_connectionString);
        var max = await connection.ExecuteScalarAsync<int?>(sql);

        return FormatNextCode(max);
    }

    /// <summary>НМ-00001, если кодов ещё нет; иначе максимальный номер + 1.</summary>
    public static string FormatNextCode(int? maxNumber)
    {
        return $"НМ-{(maxNumber ?? 0) + 1:D5}";
    }

    public async Task<НоменклатураReferencesDto> GetReferencesAsync()
    {
        const string groupsSql = """
            SELECT [Id] AS Id, [Название] AS Название
            FROM dbo.[ГруппаНоменклатуры]
            WHERE [Активен] = 1
            ORDER BY [Название]
            """;

        const string kindsSql = """
            SELECT [Id] AS Id, [Название] AS Название
            FROM dbo.[ВидНоменклатуры]
            WHERE [Активен] = 1
            ORDER BY [Название]
            """;

        const string typesSql = """
            SELECT [Id] AS Id, [Название] AS Название, [Описание] AS Описание
            FROM dbo.[ТипНоменклатуры]
            WHERE [Активен] = 1
            ORDER BY [Id]
            """;

        const string unitsSql = """
            SELECT [Id] AS Id, [Название] AS Название
            FROM dbo.[ЕдИзмерения]
            ORDER BY [Название]
            """;

        await using var connection = new SqlConnection(_connectionString);

        return new НоменклатураReferencesDto
        {
            Группы = (await connection.QueryAsync<СправочникDto>(groupsSql)).ToList(),
            Виды = (await connection.QueryAsync<СправочникDto>(kindsSql)).ToList(),
            Типы = (await connection.QueryAsync<ТипНоменклатурыDto>(typesSql)).ToList(),
            Единицы = (await connection.QueryAsync<СправочникDto>(unitsSql)).ToList(),
        };
    }

    public async Task<IReadOnlyList<НоменклатураАдминDto>> SearchAdminAsync(
        string? q, int? типId, int? группаId, int? видId, int? единицаId,
        DateTime? датаС, DateTime? датаПо, int limit,
        string? статусВитрины = null)
    {
        const string sql = """
            SELECT TOP (@limit)
                   n.[Id] AS Id,
                   n.[Код] AS Код,
                   n.[Артикул] AS Артикул,
                   n.[Название] AS Название,
                   n.[ТипId] AS ТипId,
                   t.[Название] AS Тип,
                   n.[ГруппаId] AS ГруппаId,
                   g.[Название] AS Группа,
                   n.[ВидНоменклатурыId] AS ВидId,
                   v.[Название] AS Вид,
                   n.[БазоваяЕдИзмId] AS БазоваяЕдИзмId,
                   e.[Название] AS ЕдИзм,
                   n.[ЦенаЗакупочная] AS ЦенаЗакупочная,
                   n.[ЦенаПродажная] AS ЦенаПродажная,
                   n.[ПоказыватьВМагазине] AS ПоказыватьВМагазине,
                   CAST(CASE WHEN tv.[Опубликован] = 1 THEN 1 ELSE 0 END AS bit) AS Опубликован,
                   tv.[Slug] AS Slug,
                   CAST(CASE WHEN EXISTS (
                            SELECT 1 FROM dbo.[ФотоВитрины] f
                            WHERE f.[НоменклатураId] = n.[Id])
                        OR EXISTS (
                            SELECT 1 FROM dbo.[ФотоНоменклатуры] w
                            WHERE w.[НоменклатураId] = n.[Id])
                        THEN 1 ELSE 0 END AS bit) AS ЕстьФото,
                   CAST(CASE WHEN NULLIF(tv.[КраткоеОписание], N'') IS NOT NULL
                        THEN 1 ELSE 0 END AS bit) AS ЕстьКраткоеОписание,
                   n.[ДатаСоздания] AS ДатаСоздания
            FROM dbo.[Номенклатура] n
            LEFT JOIN dbo.[ТипНоменклатуры] t ON t.[Id] = n.[ТипId]
            LEFT JOIN dbo.[ГруппаНоменклатуры] g ON g.[Id] = n.[ГруппаId]
            LEFT JOIN dbo.[ВидНоменклатуры] v ON v.[Id] = n.[ВидНоменклатурыId]
            LEFT JOIN dbo.[ЕдИзмерения] e ON e.[Id] = n.[БазоваяЕдИзмId]
            LEFT JOIN dbo.[ТоварВитрины] tv ON tv.[НоменклатураId] = n.[Id]
            WHERE n.[Активен] = 1
              AND (@типId IS NULL OR n.[ТипId] = @типId)
              AND (@группаId IS NULL OR n.[ГруппаId] = @группаId)
              AND (@видId IS NULL OR n.[ВидНоменклатурыId] = @видId)
              AND (@единицаId IS NULL OR n.[БазоваяЕдИзмId] = @единицаId)
              AND (@q IS NULL
                   OR n.[Название] LIKE @like
                   OR n.[Артикул] LIKE @like
                   OR n.[Код] LIKE @like)
              AND (@датаС IS NULL OR n.[ДатаСоздания] >= @датаС)
              AND (@датаПо IS NULL OR n.[ДатаСоздания] < DATEADD(day, 1, @датаПо))
              AND (@статус IS NULL
                   OR (@статус = N'published' AND tv.[Опубликован] = 1)
                   OR (@статус = N'draft'
                       AND (tv.[Опубликован] IS NULL OR tv.[Опубликован] = 0))
                   OR (@статус = N'no-photo'
                       AND NOT EXISTS (
                           SELECT 1 FROM dbo.[ФотоВитрины] f
                           WHERE f.[НоменклатураId] = n.[Id])
                       AND NOT EXISTS (
                           SELECT 1 FROM dbo.[ФотоНоменклатуры] w
                           WHERE w.[НоменклатураId] = n.[Id]))
                   OR (@статус = N'incomplete'
                       AND (tv.[Опубликован] IS NULL OR tv.[Опубликован] = 0)
                       AND (tv.[Slug] IS NULL
                            OR NULLIF(tv.[КраткоеОписание], N'') IS NULL
                            OR (NOT EXISTS (
                                    SELECT 1 FROM dbo.[ФотоВитрины] f
                                    WHERE f.[НоменклатураId] = n.[Id])
                                AND NOT EXISTS (
                                    SELECT 1 FROM dbo.[ФотоНоменклатуры] w
                                    WHERE w.[НоменклатураId] = n.[Id])))))
            ORDER BY n.[ДатаСоздания] DESC, n.[Название]
            """;

        var text = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        var status = string.IsNullOrWhiteSpace(статусВитрины)
            ? null
            : статусВитрины.Trim().ToLowerInvariant();

        await using var connection = new SqlConnection(_connectionString);

        var rows = await connection.QueryAsync<НоменклатураАдминDto>(
            sql,
            new
            {
                limit = Math.Clamp(limit, 1, 500),
                типId,
                группаId,
                видId,
                единицаId,
                q = text,
                like = text is null ? null : $"%{EscapeLike(text)}%",
                датаС,
                датаПо,
                статус = status,
            });

        return rows.ToList();
    }

    public async Task<НоменклатураКарточкаDto?> GetCardAsync(int id)
    {
        const string cardSql = """
            SELECT n.[Id] AS Id,
                   n.[Код] AS Код,
                   n.[Артикул] AS Артикул,
                   n.[Название] AS Название,
                   n.[КраткоеНазвание] AS КраткоеНазвание,
                   n.[ГруппаId] AS ГруппаId,
                   g.[Название] AS Группа,
                   n.[ТипId] AS ТипId,
                   t.[Название] AS Тип,
                   n.[ВидНоменклатурыId] AS ВидНоменклатурыId,
                   v.[Название] AS Вид,
                   n.[БазоваяЕдИзмId] AS БазоваяЕдИзмId,
                   e.[Название] AS ЕдИзм,
                   n.[ЦенаЗакупочная] AS ЦенаЗакупочная,
                   n.[ЦенаПродажная] AS ЦенаПродажная,
                   n.[ЦенаОптовая] AS ЦенаОптовая,
                   n.[МинимальныйОстаток] AS МинимальныйОстаток,
                   n.[МаксимальныйОстаток] AS МаксимальныйОстаток,
                   n.[СрокГодности] AS СрокГодности,
                   n.[СтранаПроисхождения] AS СтранаПроисхождения,
                   n.[Описание] AS Описание,
                   n.[Активен] AS Активен,
                   n.[ПоказыватьВМагазине] AS ПоказыватьВМагазине,
                   n.[ДатаСоздания] AS ДатаСоздания,
                   n.[ДатаИзменения] AS ДатаИзменения,
                   f.[ОтносительныйПуть] AS ФотоОтносительныйПуть
            FROM dbo.[Номенклатура] n
            LEFT JOIN dbo.[ГруппаНоменклатуры] g ON g.[Id] = n.[ГруппаId]
            LEFT JOIN dbo.[ТипНоменклатуры] t ON t.[Id] = n.[ТипId]
            LEFT JOIN dbo.[ВидНоменклатуры] v ON v.[Id] = n.[ВидНоменклатурыId]
            LEFT JOIN dbo.[ЕдИзмерения] e ON e.[Id] = n.[БазоваяЕдИзмId]
            LEFT JOIN dbo.[ФотоНоменклатуры] f ON f.[НоменклатураId] = n.[Id]
            WHERE n.[Id] = @id
            """;

        const string characteristicsSql = """
            SELECT val.[Id] AS Id,
                   val.[ХарактеристикаId] AS ХарактеристикаId,
                   h.[Название] AS Название,
                   val.[Значение] AS Значение
            FROM dbo.[ЗначениеХарактеристики] val
            JOIN dbo.[Характеристика] h ON h.[Id] = val.[ХарактеристикаId]
            WHERE val.[НоменклатураId] = @id
            ORDER BY h.[Порядок], h.[Название]
            """;

        await using var connection = new SqlConnection(_connectionString);

        var row = await connection.QuerySingleOrDefaultAsync<КарточкаRow>(
            cardSql, new { id });

        if (row is null)
        {
            return null;
        }

        var characteristics = (await connection.QueryAsync<ХарактеристикаЗначениеDto>(
            characteristicsSql, new { id })).ToList();

        return new НоменклатураКарточкаDto
        {
            Id = row.Id,
            Код = row.Код,
            Артикул = row.Артикул,
            Название = row.Название,
            КраткоеНазвание = row.КраткоеНазвание,
            ГруппаId = row.ГруппаId,
            Группа = row.Группа,
            ТипId = row.ТипId,
            Тип = row.Тип,
            ВидНоменклатурыId = row.ВидНоменклатурыId,
            Вид = row.Вид,
            БазоваяЕдИзмId = row.БазоваяЕдИзмId,
            ЕдИзм = row.ЕдИзм,
            ЦенаЗакупочная = row.ЦенаЗакупочная,
            ЦенаПродажная = row.ЦенаПродажная,
            ЦенаОптовая = row.ЦенаОптовая,
            МинимальныйОстаток = row.МинимальныйОстаток,
            МаксимальныйОстаток = row.МаксимальныйОстаток,
            СрокГодности = row.СрокГодности,
            СтранаПроисхождения = row.СтранаПроисхождения,
            Описание = row.Описание,
            Активен = row.Активен,
            ПоказыватьВМагазине = row.ПоказыватьВМагазине,
            ФотоОтносительныйПуть = row.ФотоОтносительныйПуть,
            Характеристики = characteristics,
            ДатаСоздания = row.ДатаСоздания,
            ДатаИзменения = row.ДатаИзменения,
        };
    }

    public async Task<bool> UpdateCardAsync(
        int id,
        ОбновитьНоменклатуруКарточкуDto request)
    {
        const string updateSql = """
            UPDATE dbo.[Номенклатура]
            SET [Артикул] = @артикул,
                [Название] = @название,
                [КраткоеНазвание] = @краткое,
                [ГруппаId] = @группаId,
                [ТипId] = COALESCE(@типId, [ТипId]),
                [ВидНоменклатурыId] = @видId,
                [БазоваяЕдИзмId] = @едИзм,
                [ЦенаЗакупочная] = @ценаЗакупочная,
                [ЦенаПродажная] = @ценаПродажная,
                [ЦенаОптовая] = @ценаОптовая,
                [МинимальныйОстаток] = @минОстаток,
                [МаксимальныйОстаток] = @максОстаток,
                [СрокГодности] = @срокГодности,
                [СтранаПроисхождения] = @страна,
                [Описание] = @описание,
                [Активен] = COALESCE(@активен, [Активен]),
                [ПоказыватьВМагазине] = COALESCE(@показывать, [ПоказыватьВМагазине]),
                [ДатаИзменения] = GETDATE()
            WHERE [Id] = @id
            """;

        const string deleteCharacteristicsSql = """
            DELETE FROM dbo.[ЗначениеХарактеристики]
            WHERE [НоменклатураId] = @id
            """;

        const string insertCharacteristicSql = """
            INSERT INTO dbo.[ЗначениеХарактеристики]
                ([НоменклатураId], [ХарактеристикаId], [Значение])
            VALUES (@id, @characteristicId, @value)
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        try
        {
            var affected = await connection.ExecuteAsync(
                updateSql,
                new
                {
                    id,
                    артикул = string.IsNullOrWhiteSpace(request.Артикул)
                        ? null
                        : request.Артикул.Trim(),
                    название = request.Название?.Trim(),
                    краткое = string.IsNullOrWhiteSpace(request.КраткоеНазвание)
                        ? null
                        : request.КраткоеНазвание.Trim(),
                    группаId = request.ГруппаId,
                    типId = request.ТипId,
                    видId = request.ВидНоменклатурыId,
                    едИзм = request.БазоваяЕдИзмId > 0
                        ? request.БазоваяЕдИзмId
                        : null,
                    ценаЗакупочная = request.ЦенаЗакупочная,
                    ценаПродажная = request.ЦенаПродажная,
                    ценаОптовая = request.ЦенаОптовая,
                    минОстаток = request.МинимальныйОстаток,
                    максОстаток = request.МаксимальныйОстаток,
                    срокГодности = request.СрокГодности,
                    страна = string.IsNullOrWhiteSpace(request.СтранаПроисхождения)
                        ? null
                        : request.СтранаПроисхождения.Trim(),
                    описание = string.IsNullOrWhiteSpace(request.Описание)
                        ? null
                        : request.Описание.Trim(),
                    активен = request.Активен,
                    показывать = request.ПоказыватьВМагазине,
                },
                transaction);

            if (affected == 0)
            {
                await transaction.RollbackAsync();
                return false;
            }

            if (request.Характеристики is not null)
            {
                await connection.ExecuteAsync(
                    deleteCharacteristicsSql,
                    new { id },
                    transaction);

                foreach (var characteristic in NormalizeCardCharacteristics(request.Характеристики))
                {
                    await connection.ExecuteAsync(
                        insertCharacteristicSql,
                        new
                        {
                            id,
                            characteristicId = characteristic.ХарактеристикаId,
                            value = characteristic.Значение,
                        },
                        transaction);
                }
            }

            await transaction.CommitAsync();
            return true;
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync();
            }
            catch (Exception rollbackException)
                when (rollbackException is InvalidOperationException or SqlException)
            {
                // Триггер уже откатил транзакцию.
            }

            throw;
        }
    }

    public async Task<bool> HasMovementsAsync(int id)
    {
        const string sql = """
            SELECT CASE WHEN
                EXISTS (SELECT 1 FROM dbo.[Приход] WHERE [НоменклатураId] = @id)
                OR EXISTS (SELECT 1 FROM dbo.[Расход] WHERE [НоменклатураId] = @id)
                THEN 1 ELSE 0 END
            """;

        await using var connection = new SqlConnection(_connectionString);

        return await connection.ExecuteScalarAsync<int>(sql, new { id }) == 1;
    }

    public async Task<bool> UpdateAsync(int id, ИзменитьНоменклатуруDto request)
    {
        const string sql = """
            UPDATE dbo.[Номенклатура]
            SET [Название]          = COALESCE(@название, [Название]),
                [КраткоеНазвание]   = COALESCE(@краткое, [КраткоеНазвание]),
                [Артикул]           = COALESCE(@артикул, [Артикул]),
                [ГруппаId]          = COALESCE(@группаId, [ГруппаId]),
                [ТипId]             = COALESCE(@типId, [ТипId]),
                [ВидНоменклатурыId] = COALESCE(@видId, [ВидНоменклатурыId]),
                [ЦенаЗакупочная]    = COALESCE(@ценаЗакупочная, [ЦенаЗакупочная]),
                [ЦенаПродажная]     = COALESCE(@ценаПродажная, [ЦенаПродажная]),
                [Активен]           = COALESCE(@активен, [Активен]),
                [ДатаИзменения]     = GETDATE()
            WHERE [Id] = @id
            """;

        await using var connection = new SqlConnection(_connectionString);

        return await connection.ExecuteAsync(sql, new
        {
            id,
            название = string.IsNullOrWhiteSpace(request.Название) ? null : request.Название.Trim(),
            краткое = string.IsNullOrWhiteSpace(request.КраткоеНазвание) ? null : request.КраткоеНазвание.Trim(),
            артикул = request.Артикул?.Trim(),
            группаId = request.ГруппаId,
            типId = request.ТипId,
            видId = request.ВидНоменклатурыId,
            ценаЗакупочная = request.ЦенаЗакупочная,
            ценаПродажная = request.ЦенаПродажная,
            активен = request.Активен,
        }) > 0;
    }

    public async Task<IReadOnlyList<ХарактеристикаВидаDto>> GetCharacteristicsAsync(int видId)
    {
        const string characteristicsSql = """
            SELECT h.[Id]               AS Id,
                   h.[Название]         AS Название,
                   t.[Название]         AS ТипЗначения,
                   h.[Обязательный]     AS Обязательный,
                   h.[Минимум]          AS Минимум,
                   h.[Максимум]         AS Максимум,
                   h.[МаксимальнаяДлина] AS МаксимальнаяДлина
            FROM dbo.[Характеристика] AS h
            JOIN dbo.[ТипЗначения] AS t ON t.[Id] = h.[ТипЗначенияId]
            WHERE h.[ВидНоменклатурыId] = @видId
              AND h.[Активен] = 1
            ORDER BY h.[Порядок], h.[Название]
            """;

        const string valuesSql = """
            SELECT s.[ХарактеристикаId] AS ХарактеристикаId,
                   s.[Значение]         AS Значение
            FROM dbo.[СписокЗначений] AS s
            JOIN dbo.[Характеристика] AS h ON h.[Id] = s.[ХарактеристикаId]
            WHERE h.[ВидНоменклатурыId] = @видId
            ORDER BY s.[Порядок], s.[Значение]
            """;

        await using var connection = new SqlConnection(_connectionString);

        var rows = (await connection.QueryAsync<ХарактеристикаВидаDto>(
            characteristicsSql, new { видId })).ToList();

        var values = (await connection.QueryAsync<СписокЗначенийRow>(
            valuesSql, new { видId })).ToList();

        return rows
            .Select(row => new ХарактеристикаВидаDto
            {
                Id = row.Id,
                Название = row.Название,
                ТипЗначения = row.ТипЗначения,
                Обязательный = row.Обязательный,
                Минимум = row.Минимум,
                Максимум = row.Максимум,
                МаксимальнаяДлина = row.МаксимальнаяДлина,
                СписокЗначений = values
                    .Where(item => item.ХарактеристикаId == row.Id)
                    .Select(item => item.Значение)
                    .ToList(),
            })
            .ToList();
    }

    public async Task<int> CreateAsync(СоздатьНоменклатуруRequest request)
    {
        const string insertNomenclatureSql = """
            INSERT INTO dbo.[Номенклатура]
                ([Код], [Артикул], [Название], [КраткоеНазвание],
                 [ГруппаId], [ТипId], [ВидНоменклатурыId],
                 [БазоваяЕдИзмId], [ЦенаЗакупочная], [ЦенаПродажная], [Активен],
                 [ПоказыватьВМагазине])
            VALUES
                (@Код, @Артикул, @Название, @КраткоеНазвание,
                 @ГруппаId, @ТипId, @ВидНоменклатурыId,
                 @БазоваяЕдИзмId, @ЦенаЗакупочная, @ЦенаПродажная, 1,
                 @ПоказыватьВМагазине);

            SELECT CAST(SCOPE_IDENTITY() AS int);
            """;

        const string insertCharacteristicSql = """
            INSERT INTO dbo.[ЗначениеХарактеристики]
                ([НоменклатураId], [ХарактеристикаId], [Значение])
            VALUES (@newId, @characteristicId, @value)
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        try
        {
            var newId = await connection.ExecuteScalarAsync<int>(
                insertNomenclatureSql,
                new
                {
                    Код = request.Код.Trim(),
                    Артикул = string.IsNullOrWhiteSpace(request.Артикул)
                        ? null
                        : request.Артикул.Trim(),
                    Название = request.Название.Trim(),
                    КраткоеНазвание = string.IsNullOrWhiteSpace(request.КраткоеНазвание)
                        ? null
                        : request.КраткоеНазвание.Trim(),
                    request.ГруппаId,
                    request.ТипId,
                    request.ВидНоменклатурыId,
                    БазоваяЕдИзмId = request.БазоваяЕдИзмId > 0
                        ? request.БазоваяЕдИзмId
                        : null,
                    request.ЦенаЗакупочная,
                    request.ЦенаПродажная,
                    ПоказыватьВМагазине = ResolveWebshopVisibility(
                        request.ПоказыватьВМагазине, request.ТипId),
                },
                transaction);

            foreach (var characteristic in NormalizeCharacteristics(request.Характеристики))
            {
                await connection.ExecuteAsync(
                    insertCharacteristicSql,
                    new
                    {
                        newId,
                        characteristicId = characteristic.ХарактеристикаId,
                        value = characteristic.Значение,
                    },
                    transaction);
            }

            await transaction.CommitAsync();

            return newId;
        }
        catch
        {
            // Триггер проверки значений (THROW 51002) делает ROLLBACK сам,
            // после чего транзакция уже завершена и повторный откат бросает
            // InvalidOperationException — он не должен скрывать исходную ошибку.
            try
            {
                await transaction.RollbackAsync();
            }
            catch (Exception rollbackException)
                when (rollbackException is InvalidOperationException or SqlException)
            {
                // Транзакция уже откачена базой.
            }

            throw;
        }
    }

    /// <summary>
    /// Флаг витрины: явное значение важнее типа. Если не задан —
    /// ТипId = 1 (Товар) считается товаром для магазина, остальное — нет.
    /// </summary>
    public static bool ResolveWebshopVisibility(bool? explicitFlag, int типId) =>
        explicitFlag ?? типId == 1;

    /// <summary>
    /// Пустое значение характеристики означает «не задано»: строку не пишем,
    /// и тогда действует значение по умолчанию вида (иначе триггер
    /// TR_ЗначениеХарактеристики_Проверка отклонит пустую строку для List).
    /// Дубли по характеристике схлопываем: (НоменклатураId, ХарактеристикаId)
    /// уникальны.
    /// </summary>
    public static IReadOnlyList<ЗначениеХарактеристикиRequest> NormalizeCharacteristics(
        IEnumerable<ЗначениеХарактеристикиRequest> characteristics)
    {
        return characteristics
            .Where(item => !string.IsNullOrWhiteSpace(item.Значение))
            .GroupBy(item => item.ХарактеристикаId)
            .Select(group => new ЗначениеХарактеристикиRequest
            {
                ХарактеристикаId = group.Key,
                Значение = group.Last().Значение.Trim(),
            })
            .ToList();
    }

    private static IReadOnlyList<ХарактеристикаЗначениеDto> NormalizeCardCharacteristics(
        IEnumerable<ХарактеристикаЗначениеDto> characteristics)
    {
        return characteristics
            .Where(item => item.ХарактеристикаId > 0
                && !string.IsNullOrWhiteSpace(item.Значение))
            .GroupBy(item => item.ХарактеристикаId)
            .Select(group => new ХарактеристикаЗначениеDto
            {
                ХарактеристикаId = group.Key,
                Значение = group.Last().Значение.Trim(),
            })
            .ToList();
    }

    private static string EscapeLike(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_")
            .Replace("[", "\\[");

    private sealed class КарточкаRow
    {
        public int Id { get; set; }
        public string Код { get; set; } = null!;
        public string? Артикул { get; set; }
        public string Название { get; set; } = null!;
        public string? КраткоеНазвание { get; set; }
        public int? ГруппаId { get; set; }
        public string? Группа { get; set; }
        public int ТипId { get; set; }
        public string? Тип { get; set; }
        public int? ВидНоменклатурыId { get; set; }
        public string? Вид { get; set; }
        public int? БазоваяЕдИзмId { get; set; }
        public string? ЕдИзм { get; set; }
        public decimal? ЦенаЗакупочная { get; set; }
        public decimal? ЦенаПродажная { get; set; }
        public decimal? ЦенаОптовая { get; set; }
        public decimal? МинимальныйОстаток { get; set; }
        public decimal? МаксимальныйОстаток { get; set; }
        public int? СрокГодности { get; set; }
        public string? СтранаПроисхождения { get; set; }
        public string? Описание { get; set; }
        public bool Активен { get; set; }
        public bool ПоказыватьВМагазине { get; set; }
        public string? ФотоОтносительныйПуть { get; set; }
        public DateTime ДатаСоздания { get; set; }
        public DateTime? ДатаИзменения { get; set; }
    }

    private sealed class СписокЗначенийRow
    {
        public int ХарактеристикаId { get; set; }
        public string Значение { get; set; } = null!;
    }

    // Dapper не умеет маппить в ValueTuple — только в класс.
    private sealed class ВекторСтатистика
    {
        public int Total { get; set; }

        public int WithVector { get; set; }
    }
}

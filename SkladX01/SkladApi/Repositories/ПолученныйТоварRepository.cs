using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class ПолученныйТоварRepository : IПолученныйТоварRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public ПолученныйТоварRepository(IConfiguration configuration)
    {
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

    public async Task<IReadOnlyList<ПолученныйТоварDto>> GetByDealIdAsync(Guid dealId)
    {
        const string sql = """
            SELECT i."UETR" AS "Id",
                   (CASE WHEN MIN(i."Type") = 6 THEN 'ВП-' ELSE 'П-' END)
                       || UPPER(RIGHT(i."UETR"::text, 6)) AS "Номер",
                   MIN(i."Date") AS "Дата",
                   SUM(i."Sum")::numeric(18, 2) AS "Сумма",
                   s."КодСделки" AS "СделкаId",
                   MIN(i."Id") AS "AuditId",
                   (MAX(CASE WHEN a."Id" IS NULL THEN 0 ELSE 1 END) = 1) AS "Изменялась"
            FROM "Приход" AS i
            INNER JOIN "СделкаПоставщика" AS s
                ON s."КодСделки" = i."КодСделкиПоставщика"
            LEFT JOIN "AuditLog" AS a
                ON a."EntityType" = 'SupplierInvoice'
               AND a."EntityId" = i."Id"
            WHERE s."КодСделки" = @dealId
            GROUP BY i."UETR", s."КодСделки"
            ORDER BY MIN(i."Date"), i."UETR"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var products = await connection.QueryAsync<ПолученныйТоварDto>(
            sql, new { dealId });

        return products.ToList();
    }

    public async Task<bool> ReceiptBelongsToDealAsync(
        Guid dealId,
        Guid receiptId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 1
            FROM "Приход" AS i
            WHERE i."UETR" = @receiptId
              AND i."КодСделкиПоставщика" = @dealId
            LIMIT 1
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var found = await connection.QueryFirstOrDefaultAsync<int?>(
            new CommandDefinition(
                sql, new { dealId, receiptId }, cancellationToken: cancellationToken));

        return found is not null;
    }

    public async Task<IReadOnlyList<СтрокаПриходаDto>> GetRowsAsync(
        Guid receiptId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT i."Id" AS "Id",
                   i."НоменклатураId" AS "НоменклатураId",
                   n."Название" AS "Номенклатура",
                   COALESCE(e."Сокращение", '') AS "Единица",
                   i."Quantity" AS "Количество",
                   i."Price" AS "Цена",
                   i."Sum" AS "Сумма"
            FROM "Приход" AS i
            INNER JOIN "Номенклатура" AS n ON n."Id" = i."НоменклатураId"
            LEFT JOIN "ЕдИзмерения" AS e ON e."Id" = n."БазоваяЕдИзмId"
            WHERE i."UETR" = @receiptId
            ORDER BY i."Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var rows = await connection.QueryAsync<СтрокаПриходаDto>(
            new CommandDefinition(
                sql, new { receiptId }, cancellationToken: cancellationToken));

        return rows.ToList();
    }

    public async Task<СозданиеПриходаРезультат> CreateAsync(
        Guid dealId,
        DateTime? date,
        string? comment,
        IReadOnlyList<СоздатьСтрокуПриходаDto> rows,
        bool возврат,
        CancellationToken cancellationToken = default)
    {
        var дата = PostgresTime.AsUtc(date ?? DateTime.Now);
        var uetr = Guid.NewGuid();
        var префикс = возврат ? "ВП-" : "П-";
        var номер = префикс + uetr.ToString("N")[^6..].ToUpperInvariant();
        // 1 — закупка, 6 — возврат поставщику (отрицательные Quantity и Sum).
        var тип = возврат ? 6 : 1;
        var комментарий = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var поставщикId = await connection.QueryFirstOrDefaultAsync<int?>(
                new CommandDefinition(
                    "SELECT \"ПоставщикId\" FROM \"СделкаПоставщика\" WHERE \"КодСделки\" = @dealId",
                    new { dealId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (поставщикId is null)
            {
                return new СозданиеПриходаРезультат(
                    СозданиеПриходаСтатус.СделкаНеНайдена);
            }

            var warehouseId = await connection.QueryFirstOrDefaultAsync<int?>(
                new CommandDefinition(
                    "SELECT \"Id\" FROM \"Склад\" ORDER BY \"Id\" LIMIT 1",
                    transaction: transaction,
                    cancellationToken: cancellationToken));

            if (warehouseId is null)
            {
                return new СозданиеПриходаРезультат(
                    СозданиеПриходаСтатус.НетСклада);
            }

            var ids = rows
                .Select(row => row.НоменклатураId)
                .Distinct()
                .ToArray();

            var existing = (await connection.QueryAsync<int>(
                new CommandDefinition(
                    "SELECT \"Id\" FROM \"Номенклатура\" WHERE \"Id\" = ANY(@ids)",
                    new { ids },
                    transaction,
                    cancellationToken: cancellationToken))).ToHashSet();

            var missing = ids
                .Where(id => !existing.Contains(id))
                .Select(id => (int?)id)
                .FirstOrDefault();

            if (missing is not null)
            {
                return new СозданиеПриходаРезультат(
                    СозданиеПриходаСтатус.НоменклатураНеНайдена,
                    НоменклатураId: missing);
            }

            var lines = rows.Select(row =>
            {
                var количество = возврат ? -row.Количество : row.Количество;

                return new
                {
                    row.НоменклатураId,
                    row.Цена,
                    Количество = количество,
                    Sum = Math.Round(
                        количество * row.Цена, 2, MidpointRounding.AwayFromZero),
                };
            }).ToArray();

            // TR_Приход_Проверка сверяет Type и ПоставщикId: 1 — закупка,
            // 6 — возврат поставщику (отрицательные Quantity и Sum).
            await connection.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "Приход"
                        ("UETR", "Date", "Type", "ПоставщикId", "КодСделкиПоставщика",
                         "НоменклатураId", "СкладId", "Quantity", "Price", "Sum", "Comment")
                    VALUES
                        (@uetr, @дата, @тип, @поставщикId, @dealId,
                         @НоменклатураId, @warehouseId, @Количество, @Цена, @Sum, @комментарий)
                    """,
                    lines.Select(line => new
                    {
                        uetr,
                        дата,
                        тип,
                        поставщикId,
                        dealId,
                        warehouseId,
                        line.НоменклатураId,
                        line.Количество,
                        line.Цена,
                        line.Sum,
                        комментарий,
                    }),
                    transaction,
                    cancellationToken: cancellationToken));

            var сумма = Math.Round(
                lines.Sum(line => line.Sum), 2, MidpointRounding.AwayFromZero);

            await transaction.CommitAsync(cancellationToken);

            return new СозданиеПриходаРезультат(
                СозданиеПриходаСтатус.Успех,
                new ПолученныйТоварDto
                {
                    Id = uetr,
                    Номер = номер,
                    Дата = дата,
                    Сумма = сумма,
                    СделкаId = dealId,
                    AuditId = 0,
                    Изменялась = false,
                });
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception rollbackException)
                when (rollbackException is InvalidOperationException or NpgsqlException)
            {
                // Транзакция уже откачена базой (например, триггером).
            }

            throw;
        }
    }
}

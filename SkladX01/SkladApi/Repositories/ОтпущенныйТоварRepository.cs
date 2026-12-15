using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class ОтпущенныйТоварRepository : IОтпущенныйТоварRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public ОтпущенныйТоварRepository(IConfiguration configuration)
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

    public async Task<IReadOnlyList<ОтпущенныйТоварDto>> GetByDealIdAsync(Guid dealId)
    {
        const string sql = """
            SELECT n."Id" AS "Id",
                   n."Номер" AS "Номер",
                   n."Дата" AS "Дата",
                   SUM(r."Sum")::numeric(18, 2) AS "Сумма",
                   s."КодСделки" AS "СделкаId",
                   EXISTS
                   (
                       SELECT 1 FROM "AuditLog" AS a
                       WHERE a."EntityType" = 'Invoice'
                         AND a."EntityId" = n."Id"
                   ) AS "Изменялась"
            FROM "НакладнаяРасход" AS n
            INNER JOIN "Расход" AS r
                ON r."НакладнаяId" = n."Id"
            INNER JOIN "Сделка" AS s
                ON s."КодСделки" = n."КодСделки"
            WHERE s."КодСделки" = @dealId
            GROUP BY n."Id", n."Номер", n."Дата", s."КодСделки"
            ORDER BY n."Дата", n."Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var products = await connection.QueryAsync<ОтпущенныйТоварDto>(sql, new { dealId });

        return products.ToList();
    }

    public async Task<bool> InvoiceBelongsToDealAsync(
        Guid dealId,
        int invoiceId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 1
            FROM "НакладнаяРасход" AS n
            WHERE n."Id" = @invoiceId
              AND n."КодСделки" = @dealId
            LIMIT 1
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var found = await connection.QueryFirstOrDefaultAsync<int?>(
            new CommandDefinition(
                sql, new { dealId, invoiceId }, cancellationToken: cancellationToken));

        return found is not null;
    }

    public async Task<IReadOnlyList<СтрокаНакладнойDto>> GetRowsAsync(
        int invoiceId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT r."Id" AS "Id",
                   r."НоменклатураId" AS "НоменклатураId",
                   n."Название" AS "Номенклатура",
                   COALESCE(e."Сокращение", '') AS "Единица",
                   r."Quantity" AS "Количество",
                   r."Price" AS "Цена",
                   r."Sum" AS "Сумма"
            FROM "Расход" AS r
            INNER JOIN "Номенклатура" AS n ON n."Id" = r."НоменклатураId"
            LEFT JOIN "ЕдИзмерения" AS e ON e."Id" = n."БазоваяЕдИзмId"
            WHERE r."НакладнаяId" = @invoiceId
            ORDER BY r."Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var rows = await connection.QueryAsync<СтрокаНакладнойDto>(
            new CommandDefinition(
                sql, new { invoiceId }, cancellationToken: cancellationToken));

        return rows.ToList();
    }

    public async Task<СозданиеНакладнойРезультат> CreateAsync(
        Guid dealId,
        DateTime? date,
        string? comment,
        IReadOnlyList<СоздатьСтрокуНакладнойDto> rows,
        bool возврат,
        CancellationToken cancellationToken = default)
    {
        var дата = PostgresTime.AsUtc(date ?? DateTime.Now);
        var uetr = Guid.NewGuid();
        var префикс = возврат ? "В-" : "О-";
        var номер = префикс + uetr.ToString("N")[^6..].ToUpperInvariant();
        var тип = возврат ? 6 : 1;
        var комментарий = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var clientId = await connection.QueryFirstOrDefaultAsync<int?>(
                new CommandDefinition(
                    "SELECT \"КлиентId\" FROM \"Сделка\" WHERE \"КодСделки\" = @dealId",
                    new { dealId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (clientId is null)
            {
                return new СозданиеНакладнойРезультат(
                    СозданиеНакладнойСтатус.СделкаНеНайдена);
            }

            var warehouseId = await connection.QueryFirstOrDefaultAsync<int?>(
                new CommandDefinition(
                    "SELECT \"Id\" FROM \"Склад\" ORDER BY \"Id\" LIMIT 1",
                    transaction: transaction,
                    cancellationToken: cancellationToken));

            if (warehouseId is null)
            {
                return new СозданиеНакладнойРезультат(
                    СозданиеНакладнойСтатус.НетСклада);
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
                return new СозданиеНакладнойРезультат(
                    СозданиеНакладнойСтатус.НоменклатураНеНайдена,
                    НоменклатураId: missing);
            }

            var invoiceId = await connection.QuerySingleAsync<int>(
                new CommandDefinition(
                    """
                    INSERT INTO "НакладнаяРасход"
                        ("UETR", "Номер", "Дата", "КлиентId", "КодСделки", "Комментарий")
                    VALUES (@uetr, @номер, @дата, @clientId, @dealId, @комментарий)
                    RETURNING "Id"
                    """,
                    new { uetr, номер, дата, clientId, dealId, комментарий },
                    transaction,
                    cancellationToken: cancellationToken));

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

            await connection.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO "Расход"
                        ("UETR", "Date", "Type", "КлиентId", "НакладнаяId",
                         "НоменклатураId", "СкладId", "Quantity", "Price", "Sum")
                    VALUES
                        (@uetr, @дата, @тип, @clientId, @invoiceId,
                         @НоменклатураId, @warehouseId, @Количество, @Цена, @Sum)
                    """,
                    lines.Select(line => new
                    {
                        uetr,
                        дата,
                        тип,
                        clientId,
                        invoiceId,
                        warehouseId,
                        line.НоменклатураId,
                        line.Количество,
                        line.Цена,
                        line.Sum,
                    }),
                    transaction,
                    cancellationToken: cancellationToken));

            var сумма = Math.Round(
                lines.Sum(line => line.Sum), 2, MidpointRounding.AwayFromZero);

            await transaction.CommitAsync(cancellationToken);

            return new СозданиеНакладнойРезультат(
                СозданиеНакладнойСтатус.Успех,
                new ОтпущенныйТоварDto
                {
                    Id = invoiceId,
                    Номер = номер,
                    Дата = дата,
                    Сумма = сумма,
                    СделкаId = dealId,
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

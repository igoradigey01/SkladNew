using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

/// <summary>
/// Последняя цена закупки из "Приход". Возвраты (Type = 6) и нулевые
/// количества/цены не учитываются: цена должна быть реальной закупкой.
/// </summary>
public sealed class PurchasePriceRepository : IPurchasePriceRepository
{
    private readonly string _connectionString;

    public PurchasePriceRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("SkladDb")
            ?? throw new InvalidOperationException(
                "Строка подключения SkladDb не задана. Проверьте appsettings или user-secrets.");
    }

    public async Task<LastPurchasePriceDto?> GetLastAsync(
        int nomenclatureId,
        int? supplierId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT n."ЦенаЗакупочная" AS "CardPrice",
                   p."Price"          AS "Price",
                   p."Date"           AS "Date",
                   p."ReceiptNumber"  AS "ReceiptNumber",
                   p."SupplierId"     AS "SupplierId",
                   s."Название"       AS "SupplierName"
            FROM "Номенклатура" AS n
            LEFT JOIN LATERAL
            (
                SELECT i."Price" AS "Price",
                       i."Date"  AS "Date",
                       'П-' || UPPER(RIGHT(i."UETR"::text, 6)) AS "ReceiptNumber",
                       i."ПоставщикId" AS "SupplierId"
                FROM "Приход" AS i
                WHERE i."НоменклатураId" = n."Id"
                  AND i."Type" = 1
                  AND i."Quantity" > 0
                  AND i."Price" > 0
                ORDER BY CASE
                             WHEN @supplierId > 0
                                  AND i."ПоставщикId" = @supplierId THEN 0
                             ELSE 1
                         END,
                         i."Date" DESC,
                         i."Id" DESC
                LIMIT 1
            ) AS p ON true
            LEFT JOIN "Поставщик" AS s ON s."Id" = p."SupplierId"
            WHERE n."Id" = @nomenclatureId
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var row = await connection.QueryFirstOrDefaultAsync<PriceRow>(
            new CommandDefinition(
                sql,
                new { nomenclatureId, supplierId = supplierId ?? 0 },
                cancellationToken: cancellationToken));

        if (row is null)
        {
            return null;
        }

        if (row.Price is > 0)
        {
            return new LastPurchasePriceDto
            {
                Price = row.Price,
                Date = row.Date,
                ReceiptNumber = row.ReceiptNumber,
                SupplierId = row.SupplierId,
                SupplierName = row.SupplierName,
                Source = "receipt",
            };
        }

        if (row.CardPrice is > 0)
        {
            return new LastPurchasePriceDto
            {
                Price = row.CardPrice,
                Source = "card",
            };
        }

        return new LastPurchasePriceDto { Source = "none" };
    }

    private sealed class PriceRow
    {
        public decimal? CardPrice { get; set; }
        public decimal? Price { get; set; }
        public DateTime? Date { get; set; }
        public string? ReceiptNumber { get; set; }
        public int? SupplierId { get; set; }
        public string? SupplierName { get; set; }
    }
}

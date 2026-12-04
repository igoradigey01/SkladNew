using Dapper;
using Microsoft.Data.SqlClient;
using SkladApi.Dtos;

namespace SkladApi.Repositories;

/// <summary>
/// Последняя цена закупки из dbo.Приход. Возвраты (Type = 6) и нулевые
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
            SELECT n.[ЦенаЗакупочная] AS CardPrice,
                   p.[Price]          AS Price,
                   p.[Date]           AS Date,
                   p.[ReceiptNumber]  AS ReceiptNumber,
                   p.[SupplierId]     AS SupplierId,
                   s.[Название]       AS SupplierName
            FROM dbo.[Номенклатура] AS n
            OUTER APPLY
            (
                SELECT TOP (1)
                       i.[Price] AS Price,
                       i.[Date]  AS Date,
                       N'П-' + RIGHT(CONVERT(varchar(36), i.[UETR]), 6) AS ReceiptNumber,
                       i.[ПоставщикId] AS SupplierId
                FROM dbo.[Приход] AS i
                WHERE i.[НоменклатураId] = n.[Id]
                  AND i.[Type] = 1
                  AND i.[Quantity] > 0
                  AND i.[Price] > 0
                ORDER BY CASE
                             WHEN @supplierId IS NOT NULL
                                  AND i.[ПоставщикId] = @supplierId THEN 0
                             ELSE 1
                         END,
                         i.[Date] DESC,
                         i.[Id] DESC
            ) AS p
            LEFT JOIN dbo.[Поставщик] AS s ON s.[Id] = p.[SupplierId]
            WHERE n.[Id] = @nomenclatureId
            """;

        await using var connection = new SqlConnection(_connectionString);
        var row = await connection.QueryFirstOrDefaultAsync<PriceRow>(
            new CommandDefinition(
                sql,
                new { nomenclatureId, supplierId },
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

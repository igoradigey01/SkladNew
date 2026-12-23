using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

/// <summary>Текущие остатки по складам из представления vw_ОстаткиПоСкладам.</summary>
public sealed class StockRepository : IStockRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public StockRepository(IConfiguration configuration)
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

    public async Task<StockResult> GetAsync(
        int warehouseId,
        string? q,
        bool includeZero,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        var exists = await connection.ExecuteScalarAsync<int?>(
            new CommandDefinition(
                "SELECT \"Id\" FROM \"Склад\" WHERE \"Id\" = @warehouseId",
                new { warehouseId },
                cancellationToken: cancellationToken));

        if (exists is null)
        {
            return new StockResult(false, []);
        }

        var search = string.IsNullOrWhiteSpace(q) ? null : q.Trim();

        const string sql = """
            SELECT v."СкладId",
                   v."НоменклатураId",
                   n."Код",
                   n."Название",
                   COALESCE(e."Сокращение", '') AS "Единица",
                   v."Quantity" AS "Остаток"
            FROM "vw_ОстаткиПоСкладам" AS v
            INNER JOIN "Номенклатура" AS n ON n."Id" = v."НоменклатураId"
            LEFT JOIN "ЕдИзмерения" AS e ON e."Id" = n."БазоваяЕдИзмId"
            WHERE v."СкладId" = @warehouseId
              AND (@includeZero OR v."Quantity" <> 0)
              AND (@search IS NULL
                   OR n."Название" ILIKE '%' || @search || '%'
                   OR n."Код" ILIKE '%' || @search || '%')
            ORDER BY n."Название"
            """;

        var rows = await connection.QueryAsync<StockRowDto>(
            new CommandDefinition(
                sql,
                new { warehouseId, search, includeZero },
                cancellationToken: cancellationToken));

        return new StockResult(true, rows.ToList());
    }
}

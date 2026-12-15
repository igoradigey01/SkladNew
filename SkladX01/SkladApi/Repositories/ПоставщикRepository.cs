using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class ПоставщикRepository : IПоставщикRepository
{
    private const string ConnectionStringKey = "SkladDb";

    // Белый список: в SQL попадают только эти константы, никогда — строка из запроса.
    private static readonly Dictionary<string, string> SortColumns =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = "\"Id\"",
            ["name"] = "\"Название\"",
            ["city"] = "\"Город\"",
        };

    private readonly string _connectionString;

    public ПоставщикRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString(ConnectionStringKey)!;

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана. " +
                "Задайте её через user-secrets или переменные окружения.");
        }
    }

    public async Task<IReadOnlyList<ПоставщикDto>> GetAllAsync(
        string? query, string sort, bool descending)
    {
        var sortColumn = SortColumns.TryGetValue(sort, out var column)
            ? column
            : SortColumns["name"];

        var direction = descending ? "DESC" : "ASC";

        var sql = """
            SELECT "Id", "Название", "Город", "Телефон"
            FROM "Поставщик"
            WHERE 1 = 1
            """;

        var parameters = new DynamicParameters();

        if (!string.IsNullOrWhiteSpace(query))
        {
            sql += """
                 AND ("Название" ILIKE @query
                      OR "Город" ILIKE @query
                      OR "Телефон" ILIKE @query)
                """;
            parameters.Add("query", $"%{query.Trim()}%");
        }

        // "Id" обязателен вторым ключом: без него порядок равных значений «прыгает».
        sql += sortColumn == "\"Id\""
            ? $" ORDER BY \"Id\" {direction}"
            : $" ORDER BY {sortColumn} {direction}, \"Id\" {direction}";

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var suppliers = await connection.QueryAsync<ПоставщикDto>(sql, parameters);

        return suppliers.ToList();
    }

    public async Task<ПоставщикDto?> GetByIdAsync(int id)
    {
        const string sql = """
            SELECT "Id", "Название", "Город", "Телефон"
            FROM "Поставщик"
            WHERE "Id" = @id
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        return await connection.QueryFirstOrDefaultAsync<ПоставщикDto>(sql, new { id });
    }

    public async Task<ПоставщикSummaryDto?> GetSummaryAsync(int id)
    {
        const string sql = """
            SELECT p."Id" AS "ПоставщикId",
                   p."Название" AS "Название",
                   p."Город" AS "Город",
                   p."Телефон" AS "Телефон",
                   COUNT(v."КодСделки")::int AS "Сделок",
                   COALESCE(SUM(v."Получено"), 0)::numeric(18, 2) AS "Получено",
                   COALESCE(SUM(v."Отдано"), 0)::numeric(18, 2) AS "Отдано",
                   COALESCE(SUM(v."Долг"), 0)::numeric(18, 2) AS "Долг",
                   COALESCE(SUM(v."Переплата"), 0)::numeric(18, 2) AS "Переплата"
            FROM "Поставщик" AS p
            LEFT JOIN "vw_БалансСделкиПоставщика" AS v
                ON v."ПоставщикId" = p."Id"
            WHERE p."Id" = @id
            GROUP BY p."Id", p."Название", p."Город", p."Телефон"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        return await connection.QueryFirstOrDefaultAsync<ПоставщикSummaryDto>(
            sql, new { id });
    }
}

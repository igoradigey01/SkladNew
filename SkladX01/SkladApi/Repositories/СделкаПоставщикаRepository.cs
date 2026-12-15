using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class СделкаПоставщикаRepository : IСделкаПоставщикаRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public СделкаПоставщикаRepository(IConfiguration configuration)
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

    public async Task<IReadOnlyList<СделкаПоставщикаDto>> GetBySupplierIdAsync(int supplierId)
    {
        const string sql = """
            SELECT s."КодСделки" AS "Id",
                   s."НомерСделки" AS "Номер",
                   v."Долг" AS "Долг",
                   s."Комментарий" AS "Комментарий"
            FROM "СделкаПоставщика" AS s
            INNER JOIN "vw_БалансСделкиПоставщика" AS v
                ON v."КодСделки" = s."КодСделки"
            WHERE s."ПоставщикId" = @supplierId
            ORDER BY s."НомерСделки"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var deals = await connection.QueryAsync<СделкаПоставщикаDto>(
            sql, new { supplierId });

        return deals.ToList();
    }

    public async Task<СделкаПоставщикаDto> CreateAsync(
        int supplierId,
        DateTime? date,
        string? comment,
        string? number = null)
    {
        const string sqlWithGeneratedNumber = """
            INSERT INTO "СделкаПоставщика"
                ("КодСделки", "ПоставщикId", "Дата", "Комментарий")
            VALUES (gen_random_uuid(), @supplierId, COALESCE(@date, now()), @comment)
            RETURNING "КодСделки" AS "Id",
                      "НомерСделки" AS "Номер",
                      0::numeric(18, 2) AS "Долг",
                      "Комментарий" AS "Комментарий"
            """;

        const string sqlWithNumber = """
            INSERT INTO "СделкаПоставщика"
                ("КодСделки", "НомерСделки", "ПоставщикId", "Дата", "Комментарий")
            VALUES (gen_random_uuid(), @number, @supplierId, COALESCE(@date, now()), @comment)
            RETURNING "КодСделки" AS "Id",
                      "НомерСделки" AS "Номер",
                      0::numeric(18, 2) AS "Долг",
                      "Комментарий" AS "Комментарий"
            """;

        var parameters = new DynamicParameters();
        parameters.Add("supplierId", supplierId);
        parameters.Add("date", PostgresTime.AsUtc(date), System.Data.DbType.DateTime);
        parameters.Add(
            "comment",
            string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
            System.Data.DbType.String);
        parameters.Add("number", number, System.Data.DbType.String);

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        var sql = string.IsNullOrWhiteSpace(number)
            ? sqlWithGeneratedNumber
            : sqlWithNumber;

        return await connection.QuerySingleAsync<СделкаПоставщикаDto>(
            sql, parameters);
    }
}

using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class МеткаРасчетRepository : IMеткаРасчетRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public МеткаРасчетRepository(IConfiguration configuration)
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

    public async Task<IReadOnlyList<МеткаРасчетDto>> GetByClientIdAsync(int clientId)
    {
        const string sql = """
            SELECT s."КодСделки" AS "Id",
                   s."НомерСделки" AS "Номер",
                   v."Долг" AS "Долг",
                   s."Комментарий" AS "Комментарий"
            FROM "Сделка" AS s
            INNER JOIN "vw_БалансСделки" AS v
                ON v."КодСделки" = s."КодСделки"
            WHERE s."КлиентId" = @clientId
            ORDER BY s."НомерСделки"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var marks = await connection.QueryAsync<МеткаРасчетDto>(sql, new { clientId });

        return marks.ToList();
    }

    public async Task<МеткаРасчетDto> CreateAsync(
        int clientId,
        DateTime? date,
        string? comment,
        string? number = null)
    {
        const string sqlWithGeneratedNumber = """
            INSERT INTO "Сделка" ("КодСделки", "КлиентId", "Дата", "Комментарий")
            VALUES (gen_random_uuid(), @clientId, COALESCE(@date, now()), @comment)
            RETURNING "КодСделки" AS "Id",
                      "НомерСделки" AS "Номер",
                      "Комментарий" AS "Комментарий"
            """;

        const string sqlWithNumber = """
            INSERT INTO "Сделка"
                ("КодСделки", "НомерСделки", "КлиентId", "Дата", "Комментарий")
            VALUES (gen_random_uuid(), @number, @clientId, COALESCE(@date, now()), @comment)
            RETURNING "КодСделки" AS "Id",
                      "НомерСделки" AS "Номер",
                      "Комментарий" AS "Комментарий"
            """;

        // DbType задаём явно: с null/DBNull Dapper не может вывести тип параметра.
        var parameters = new DynamicParameters();
        parameters.Add("clientId", clientId);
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

        return await connection.QuerySingleAsync<МеткаРасчетDto>(sql, parameters);
    }
}

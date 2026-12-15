using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class СправочникиRepository : IСправочникиRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public СправочникиRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString(ConnectionStringKey)
            ?? throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана. " +
                "Задайте её через dotnet user-secrets или переменные окружения.");
    }

    // ---------------- Типы ----------------

    public async Task<IReadOnlyList<ТипНоменклатурыDto>> GetTypesAsync()
    {
        const string sql = """
            SELECT "Id" AS "Id", "Название" AS "Название", "Описание" AS "Описание"
            FROM "ТипНоменклатуры"
            WHERE "Активен" = true
            ORDER BY "Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return (await connection.QueryAsync<ТипНоменклатурыDto>(sql)).ToList();
    }

    public async Task<int> CreateTypeAsync(string название, string? описание)
    {
        const string sql = """
            INSERT INTO "ТипНоменклатуры" ("Название", "Описание")
            VALUES (@название, @описание)
            RETURNING "Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteScalarAsync<int>(sql, new { название, описание });
    }

    public async Task<bool> UpdateTypeAsync(int id, string? название, string? описание)
    {
        const string sql = """
            UPDATE "ТипНоменклатуры"
            SET "Название" = COALESCE(@название, "Название"),
                "Описание" = COALESCE(@описание, "Описание")
            WHERE "Id" = @id
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteAsync(sql, new { id, название, описание }) > 0;
    }

    public async Task<bool> DeactivateTypeAsync(int id)
    {
        const string sql = "UPDATE \"ТипНоменклатуры\" SET \"Активен\" = false WHERE \"Id\" = @id";

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteAsync(sql, new { id }) > 0;
    }

    // ---------------- Группы ----------------

    public async Task<IReadOnlyList<СправочникDto>> GetGroupsAsync()
    {
        const string sql = """
            SELECT "Id" AS "Id", "Название" AS "Название"
            FROM "ГруппаНоменклатуры"
            WHERE "Активен" = true
            ORDER BY "Название"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return (await connection.QueryAsync<СправочникDto>(sql)).ToList();
    }

    public async Task<int> CreateGroupAsync(string название, int? родительId)
    {
        const string sql = """
            INSERT INTO "ГруппаНоменклатуры" ("Название", "РодительId")
            VALUES (@название, @родительId)
            RETURNING "Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteScalarAsync<int>(sql, new { название, родительId });
    }

    public async Task<bool> UpdateGroupAsync(int id, string? название)
    {
        const string sql = """
            UPDATE "ГруппаНоменклатуры"
            SET "Название" = COALESCE(@название, "Название")
            WHERE "Id" = @id
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteAsync(sql, new { id, название }) > 0;
    }

    public async Task DeleteGroupAsync(int id)
    {
        const string sql = "DELETE FROM \"ГруппаНоменклатуры\" WHERE \"Id\" = @id";

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        await connection.ExecuteAsync(sql, new { id });
    }

    // ---------------- Виды ----------------

    public async Task<IReadOnlyList<СправочникDto>> GetKindsAsync()
    {
        const string sql = """
            SELECT "Id" AS "Id", "Название" AS "Название"
            FROM "ВидНоменклатуры"
            WHERE "Активен" = true
            ORDER BY "Название"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return (await connection.QueryAsync<СправочникDto>(sql)).ToList();
    }

    public async Task<int> CreateKindAsync(string название, string? описание)
    {
        const string sql = """
            INSERT INTO "ВидНоменклатуры" ("Название", "Описание")
            VALUES (@название, @описание)
            RETURNING "Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteScalarAsync<int>(sql, new { название, описание });
    }

    public async Task<bool> UpdateKindAsync(int id, string? название, string? описание)
    {
        const string sql = """
            UPDATE "ВидНоменклатуры"
            SET "Название" = COALESCE(@название, "Название"),
                "Описание" = COALESCE(@описание, "Описание")
            WHERE "Id" = @id
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteAsync(sql, new { id, название, описание }) > 0;
    }

    public async Task<bool> DeactivateKindAsync(int id)
    {
        const string sql = "UPDATE \"ВидНоменклатуры\" SET \"Активен\" = false WHERE \"Id\" = @id";

        await using var connection = PostgresConnections.CreateConnection(_connectionString);

        return await connection.ExecuteAsync(sql, new { id }) > 0;
    }
}

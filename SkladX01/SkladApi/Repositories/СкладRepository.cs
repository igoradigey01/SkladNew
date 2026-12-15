using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class СкладRepository : IСкладRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public СкладRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString(ConnectionStringKey)!;

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                $"Строка подключения '{ConnectionStringKey}' не задана. " +
                "Задайте её через user-secrets или переменные окружения.");
        }
    }

    public async Task<IReadOnlyList<СкладDto>> GetAllAsync()
    {
        const string sql = """
            SELECT "Id", "Название", "Псевдоним"
            FROM "Склад"
            ORDER BY "Название"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var warehouses = await connection.QueryAsync<СкладDto>(sql);

        return warehouses.ToList();
    }
}

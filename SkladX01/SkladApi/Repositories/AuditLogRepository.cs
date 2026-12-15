using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

/// <summary>Чтение журнала аудита — по правилу CQRS-lite только Dapper.</summary>
public class AuditLogRepository : IAuditLogRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public AuditLogRepository(IConfiguration configuration)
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

    public async Task<IReadOnlyList<AuditLogDto>> GetAsync(
        string entityType,
        long entityId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT a."Id" AS "Id",
                   a."EntityType" AS "EntityType",
                   a."EntityId" AS "EntityId",
                   a."Action" AS "Action",
                   a."ChangedByEmployeeId" AS "ChangedByEmployeeId",
                   a."ChangedByEmployeeName" AS "ChangedByEmployeeName",
                   a."Timestamp" AS "Timestamp",
                   a."OldData" AS "OldData",
                   a."NewData" AS "NewData"
            FROM "AuditLog" AS a
            WHERE a."EntityType" = @entityType
              AND a."EntityId" = @entityId
            ORDER BY a."Timestamp" DESC, a."Id" DESC
            LIMIT @limit
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var items = (await connection.QueryAsync<AuditLogDto>(
            new CommandDefinition(
                sql,
                new { entityType, entityId, limit },
                cancellationToken: cancellationToken))).ToList();

        // Npgsql уже отдаёт timestamptz с Kind = Utc; фиксируем на всякий случай,
        // чтобы JSON уходил с «Z».
        foreach (var item in items)
        {
            item.Timestamp = DateTime.SpecifyKind(item.Timestamp, DateTimeKind.Utc);
        }

        return items;
    }
}

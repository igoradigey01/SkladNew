using System.Collections.Concurrent;
using System.Data;
using Dapper;
using Npgsql;
using Pgvector;

namespace SkladDB.Data;

/// <summary>
/// Кэшированные источники данных Npgsql для сырого SQL/Dapper.
/// На каждом источнике включена поддержка pgvector (UseVector), а Dapper
/// умеет передавать/читать <see cref="Vector"/> без пакета Pgvector.Dapper.
/// </summary>
public static class PostgresConnections
{
    private static readonly ConcurrentDictionary<string, NpgsqlDataSource> DataSources = new();

    static PostgresConnections()
    {
        SqlMapper.AddTypeHandler(new VectorTypeHandler());
    }

    public static NpgsqlDataSource GetDataSource(string connectionString) =>
        DataSources.GetOrAdd(connectionString, static value =>
        {
            var builder = new NpgsqlDataSourceBuilder(value);
            builder.UseVector();

            return builder.Build();
        });

    public static NpgsqlConnection CreateConnection(string connectionString) =>
        GetDataSource(connectionString).CreateConnection();

    private sealed class VectorTypeHandler : SqlMapper.TypeHandler<Vector>
    {
        public override void SetValue(IDbDataParameter parameter, Vector? value)
        {
            parameter.Value = (object?)value ?? DBNull.Value;
        }

        public override Vector? Parse(object value) =>
            value switch
            {
                Vector vector => vector,
                null or DBNull => null,
                _ => throw new InvalidCastException(
                    $"Неожиданный тип значения векторной колонки: {value.GetType().Name}"),
            };
    }
}

/// <summary>
/// Npgsql для колонок <c>timestamptz</c> принимает только UTC.
/// Наивные даты из входных DTO считаем UTC — так же, как при миграции данных.
/// </summary>
public static class PostgresTime
{
    public static DateTime AsUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    public static DateTime? AsUtc(DateTime? value) =>
        value is null ? null : AsUtc(value.Value);
}

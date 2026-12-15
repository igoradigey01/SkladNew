using Npgsql;

namespace SkladApi.Services;

/// <summary>
/// Маппинг кодов ошибок PostgreSQL (SQLSTATE) на HTTP-ответы API.
/// Раньше здесь были номера ошибок SQL Server (547, 2601/2627, 2628/8152, 50000).
/// </summary>
public static class PostgresErrors
{
    public const string UniqueViolation = "23505";
    public const string ForeignKeyViolation = "23503";
    public const string CheckViolation = "23514";
    public const string StringDataRightTruncation = "22001";
    public const string RaiseException = "P0001";

    public static bool IsUniqueViolation(PostgresException exception) =>
        exception.SqlState == UniqueViolation;

    public static bool IsForeignKeyViolation(PostgresException exception) =>
        exception.SqlState == ForeignKeyViolation;

    public static bool IsCheckViolation(PostgresException exception) =>
        exception.SqlState == CheckViolation;

    public static bool IsConstraintViolation(PostgresException exception) =>
        exception.SqlState is ForeignKeyViolation or CheckViolation;

    public static bool IsStringTooLong(PostgresException exception) =>
        exception.SqlState == StringDataRightTruncation;

    public static bool IsTriggerRejection(PostgresException exception) =>
        exception.SqlState == RaiseException;

    public static PostgresException? Find(Exception? exception)
    {
        while (exception is not null)
        {
            if (exception is PostgresException postgres)
            {
                return postgres;
            }

            exception = exception.InnerException;
        }

        return null;
    }

    /// <summary>Уникальность нарушена, в том числе внутри DbUpdateException EF Core.</summary>
    public static bool IsUniqueViolation(Exception? exception) =>
        Find(exception) is { SqlState: UniqueViolation };
}

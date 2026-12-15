using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Repositories;

public class ОтданныеДеньгиRepository : IОтданныеДеньгиRepository
{
    private const string ConnectionStringKey = "SkladDb";

    private readonly string _connectionString;

    public ОтданныеДеньгиRepository(IConfiguration configuration)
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

    public async Task<IReadOnlyList<ОтданныеДеньгиDto>> GetByDealIdAsync(Guid dealId)
    {
        const string sql = """
            SELECT m."Id" AS "Id",
                   m."Date" AS "Дата",
                   m."Sum" AS "Сумма",
                   s."КодСделки" AS "СделкаId",
                   m."PaymentMethod" AS "СпособОплаты",
                   m."OperationType" AS "ОперацияТип",
                   m."НомерДокумента" AS "НомерДокумента",
                   m."Comment" AS "Комментарий",
                   EXISTS
                   (
                       SELECT 1 FROM "AuditLog" AS a
                       WHERE a."EntityType" = 'SupplierPayment'
                         AND a."EntityId" = m."Id"
                   ) AS "Изменялась"
            FROM "Деньги" AS m
            INNER JOIN "СделкаПоставщика" AS s
                ON s."КодСделки" = m."КодСделкиПоставщика"
            WHERE s."КодСделки" = @dealId
            ORDER BY m."Date", m."Id"
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var payments = await connection.QueryAsync<ОтданныеДеньгиDto>(
            sql, new { dealId });

        return payments.ToList();
    }

    public async Task<ОтданныеДеньгиDto?> GetByIdAsync(
        Guid dealId,
        int paymentId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT m."Id" AS "Id",
                   m."Date" AS "Дата",
                   m."Sum" AS "Сумма",
                   s."КодСделки" AS "СделкаId",
                   m."PaymentMethod" AS "СпособОплаты",
                   m."OperationType" AS "ОперацияТип",
                   m."НомерДокумента" AS "НомерДокумента",
                   m."Comment" AS "Комментарий"
            FROM "Деньги" AS m
            INNER JOIN "СделкаПоставщика" AS s
                ON s."КодСделки" = m."КодСделкиПоставщика"
            WHERE s."КодСделки" = @dealId
              AND m."Id" = @paymentId
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var payment = await connection.QueryFirstOrDefaultAsync<ОтданныеДеньгиDto>(
            new CommandDefinition(
                sql, new { dealId, paymentId }, cancellationToken: cancellationToken));

        return payment;
    }

    public async Task<СозданиеВыплатыРезультат> CreateAsync(
        Guid dealId,
        СоздатьВыплатуDto dto,
        CancellationToken cancellationToken = default)
    {
        var дата = PostgresTime.AsUtc(dto.Дата ?? DateTime.Now);
        var сумма = Math.Round(dto.Сумма, 2, MidpointRounding.AwayFromZero);
        var способ = dto.СпособОплаты ?? 1;
        // 2 — оплата выдана (выплата поставщику), 1 — оплата получена
        // (возврат от поставщика). vw_БалансСделкиПоставщика вычитает 1 из «Отдано».
        var операцияТип = dto.Возврат ? 1 : 2;
        var номер = string.IsNullOrWhiteSpace(dto.НомерДокумента)
            ? null
            : dto.НомерДокумента.Trim();
        var комментарий = string.IsNullOrWhiteSpace(dto.Комментарий)
            ? null
            : dto.Комментарий.Trim();

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var поставщикId = await connection.QueryFirstOrDefaultAsync<int?>(
                new CommandDefinition(
                    "SELECT \"ПоставщикId\" FROM \"СделкаПоставщика\" WHERE \"КодСделки\" = @dealId",
                    new { dealId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (поставщикId is null)
            {
                await transaction.RollbackAsync(cancellationToken);

                return new СозданиеВыплатыРезультат(
                    СозданиеВыплатыСтатус.СделкаНеНайдена);
            }

            var paymentId = await connection.QuerySingleAsync<int>(
                new CommandDefinition(
                    """
                    INSERT INTO "Деньги"
                        ("UETR", "Date", "OperationType", "CounterpartyId",
                         "CounterpartyType", "КодСделкиПоставщика", "Sum", "PaymentMethod",
                         "НомерДокумента", "Comment")
                    VALUES (gen_random_uuid(), @дата, @операцияТип, @поставщикId, 2, @dealId,
                            @сумма, @способ, @номер, @комментарий)
                    RETURNING "Id"
                    """,
                    new { дата, поставщикId, dealId, сумма, способ, номер, комментарий, операцияТип },
                    transaction,
                    cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);

            return new СозданиеВыплатыРезультат(
                СозданиеВыплатыСтатус.Успех,
                new ОтданныеДеньгиDto
                {
                    Id = paymentId,
                    Дата = дата,
                    Сумма = сумма,
                    СделкаId = dealId,
                    СпособОплаты = способ,
                    НомерДокумента = номер,
                    Комментарий = комментарий,
                    ОперацияТип = операцияТип,
                    Изменялась = false,
                });
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception rollbackException)
                when (rollbackException is InvalidOperationException or NpgsqlException)
            {
                // Транзакция уже откачена базой (например, триггером).
            }

            throw;
        }
    }
}

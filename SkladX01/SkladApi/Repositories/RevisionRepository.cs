using Dapper;
using Npgsql;
using SkladApi.Dtos;
using SkladDB.Data;
using SkladDB.Services;

namespace SkladApi.Repositories;

/// <summary>
/// Ревизии и ведомости остатков (вариант B: корректирующие движения Type = 5
/// с общим UETR ревизии). Остаток всегда равен SUM(Приход) - SUM(Расход).
/// </summary>
public sealed class RevisionRepository : IRevisionRepository
{
    private const string ConnectionStringKey = "SkladDb";
    private const int DraftStatus = 1;
    private const int InWorkStatus = 2;
    private const int CompletedStatus = 3;
    private const int RevisionType = 4;
    private const int AdjustmentType = 5;

    private readonly string _connectionString;
    private readonly ICurrentUserService _currentUserService;

    public RevisionRepository(
        IConfiguration configuration,
        ICurrentUserService currentUserService)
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

        _currentUserService = currentUserService;
    }

    private string? UserId => _currentUserService.UserId;

    public async Task<IReadOnlyList<RevisionListItemDto>> GetAllAsync(
        int? warehouseId,
        int? status,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT r."Code",
                   r."Type",
                   r."Status",
                   r."СкладId",
                   s."Название" AS "Склад",
                   r."DateStart",
                   r."DateEnd",
                   r."Comment",
                   r."UETR",
                   (SELECT count(*)::int FROM "Расхождение" AS x
                    WHERE x."КодРевизии" = r."Code") AS "LinesCount",
                   (SELECT count(*)::int FROM "Расхождение" AS x
                    WHERE x."КодРевизии" = r."Code" AND x."Delta" <> 0) AS "NonZeroLines"
            FROM "Ревизия" AS r
            INNER JOIN "Склад" AS s ON s."Id" = r."СкладId"
            WHERE (@warehouseId IS NULL OR r."СкладId" = @warehouseId)
              AND (@status IS NULL OR r."Status" = @status)
            ORDER BY r."DateEnd" DESC, r."Code" DESC
            """;

        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        var rows = await connection.QueryAsync<RevisionListItemDto>(
            new CommandDefinition(
                sql, new { warehouseId, status }, cancellationToken: cancellationToken));

        return rows.ToList();
    }

    public async Task<RevisionDetailDto?> GetByCodeAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return await GetDetailAsync(connection, null, code, cancellationToken);
    }

    public async Task<RevisionBatchResult> CreateAsync(
        IReadOnlyList<int> warehouseIds,
        DateTime dateStart,
        DateTime dateEnd,
        string? comment,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var ids = warehouseIds.Distinct().ToArray();
            var warehouses = (await connection.QueryAsync<WarehouseRow>(
                new CommandDefinition(
                    "SELECT \"Id\", \"Название\" FROM \"Склад\" WHERE \"Id\" = ANY(@ids)",
                    new { ids },
                    transaction,
                    cancellationToken: cancellationToken))).ToDictionary(x => x.Id, x => x.Название);

            var missing = ids.FirstOrDefault(id => !warehouses.ContainsKey(id));
            if (missing != 0)
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionBatchResult(
                    RevisionOperationStatus.СкладНеНайден, СкладId: missing);
            }

            var dateStartOnly = DateOnly.FromDateTime(dateStart);
            var dateEndOnly = DateOnly.FromDateTime(dateEnd);
            var created = new List<RevisionListItemDto>();

            foreach (var warehouseId in ids)
            {
                var code = await connection.ExecuteScalarAsync<string>(
                    new CommandDefinition(
                        """
                        SELECT 'REV-' || to_char(@dateEnd::date, 'YYYYMMDD') || '-'
                               || lpad(nextval('"seq_НомерРевизии"'::regclass)::text, 4, '0')
                        """,
                        new { dateEnd = dateEndOnly },
                        transaction,
                        cancellationToken: cancellationToken))
                    ?? throw new InvalidOperationException("Не удалось сгенерировать номер ревизии.");

                var uetr = await connection.ExecuteScalarAsync<Guid>(
                    new CommandDefinition(
                        """
                        INSERT INTO "Ревизия"
                            ("Code", "Type", "DateStart", "DateEnd", "Status",
                             "СкладId", "Comment", "СоздалId")
                        VALUES
                            (@code, @type, @dateStart, @dateEnd, @status,
                             @warehouseId, @comment, @userId)
                        RETURNING "UETR"
                        """,
                        new
                        {
                            code,
                            type = RevisionType,
                            dateStart = dateStartOnly,
                            dateEnd = dateEndOnly,
                            status = DraftStatus,
                            warehouseId,
                            comment,
                            userId = UserId,
                        },
                        transaction,
                        cancellationToken: cancellationToken));

                await connection.ExecuteAsync(
                    new CommandDefinition(
                        """
                        INSERT INTO "Расхождение"
                            ("КодРевизии", "Type", "НоменклатураId",
                             "AccountingValue", "ActualValue", "Comment", "СоздалId")
                        SELECT @code, @type, b."НоменклатураId",
                               b."Quantity", b."Quantity", NULL, @userId
                        FROM (
                            WITH m AS
                            (
                                SELECT p."НоменклатураId", p."Quantity"
                                FROM "Приход" AS p
                                WHERE p."СкладId" = @warehouseId
                                  AND (p."Date" AT TIME ZONE 'UTC')::date <= @dateEnd
                                UNION ALL
                                SELECT r."НоменклатураId", -r."Quantity"
                                FROM "Расход" AS r
                                WHERE r."СкладId" = @warehouseId
                                  AND (r."Date" AT TIME ZONE 'UTC')::date <= @dateEnd
                            )
                            SELECT m."НоменклатураId",
                                   sum(m."Quantity")::numeric(18, 3) AS "Quantity"
                            FROM m
                            GROUP BY m."НоменклатураId"
                            HAVING sum(m."Quantity") <> 0
                        ) AS b
                        """,
                        new
                        {
                            code,
                            type = RevisionType,
                            warehouseId,
                            dateEnd = dateEndOnly,
                            userId = UserId,
                        },
                        transaction,
                        cancellationToken: cancellationToken));

                var linesCount = await connection.ExecuteScalarAsync<int>(
                    new CommandDefinition(
                        "SELECT count(*)::int FROM \"Расхождение\" WHERE \"КодРевизии\" = @code",
                        new { code },
                        transaction,
                        cancellationToken: cancellationToken));

                created.Add(new RevisionListItemDto
                {
                    Code = code,
                    Type = RevisionType,
                    Status = DraftStatus,
                    СкладId = warehouseId,
                    Склад = warehouses[warehouseId],
                    DateStart = dateStart,
                    DateEnd = dateEnd,
                    Comment = comment,
                    UETR = uetr,
                    LinesCount = linesCount,
                    NonZeroLines = 0,
                });
            }

            await transaction.CommitAsync(cancellationToken);
            return new RevisionBatchResult(RevisionOperationStatus.Успех, created);
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    public async Task<RevisionLineResult> AddLineAsync(
        string code,
        int nomenclatureId,
        string? comment,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var locked = await LockRevisionAsync(connection, transaction, code, cancellationToken);
            if (locked is null)
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionLineResult(RevisionOperationStatus.РевизияНеНайдена);
            }

            if (!IsEditable(locked.Status))
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionLineResult(
                    RevisionOperationStatus.РевизияЗакрыта,
                    Message: "Ревизия уже завершена или отменена.");
            }

            var nomenclatureExists = await connection.ExecuteScalarAsync<int?>(
                new CommandDefinition(
                    "SELECT \"Id\" FROM \"Номенклатура\" WHERE \"Id\" = @nomenclatureId",
                    new { nomenclatureId },
                    transaction,
                    cancellationToken: cancellationToken));
            if (nomenclatureExists is null)
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionLineResult(RevisionOperationStatus.НоменклатураНеНайдена);
            }

            var duplicate = await connection.ExecuteScalarAsync<int?>(
                new CommandDefinition(
                    """
                    SELECT 1 FROM "Расхождение"
                    WHERE "КодРевизии" = @code AND "НоменклатураId" = @nomenclatureId
                    LIMIT 1
                    """,
                    new { code, nomenclatureId },
                    transaction,
                    cancellationToken: cancellationToken));
            if (duplicate is not null)
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionLineResult(
                    RevisionOperationStatus.Дубль,
                    Message: "Позиция уже есть в ведомости ревизии.");
            }

            var balance = await GetBalanceForNomenclatureAsync(
                connection, transaction, locked.СкладId, locked.DateEnd,
                nomenclatureId, cancellationToken);

            var lineId = await connection.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    """
                    INSERT INTO "Расхождение"
                        ("КодРевизии", "Type", "НоменклатураId",
                         "AccountingValue", "ActualValue", "Comment", "СоздалId")
                    VALUES (@code, @type, @nomenclatureId, @balance, @balance, @comment, @userId)
                    RETURNING "Id"
                    """,
                    new
                    {
                        code,
                        type = RevisionType,
                        nomenclatureId,
                        balance,
                        comment,
                        userId = UserId,
                    },
                    transaction,
                    cancellationToken: cancellationToken));

            await TouchRevisionAsync(connection, transaction, code, UserId, cancellationToken);
            var line = await GetLineAsync(connection, transaction, lineId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new RevisionLineResult(RevisionOperationStatus.Успех, line);
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    public async Task<RevisionLineResult> UpdateLineAsync(
        string code,
        int lineId,
        decimal actualValue,
        string? comment,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var locked = await LockRevisionAsync(connection, transaction, code, cancellationToken);
            if (locked is null)
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionLineResult(RevisionOperationStatus.РевизияНеНайдена);
            }

            if (!IsEditable(locked.Status))
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionLineResult(
                    RevisionOperationStatus.РевизияЗакрыта,
                    Message: "Ревизия уже завершена или отменена.");
            }

            var updated = await connection.ExecuteScalarAsync<int?>(
                new CommandDefinition(
                    """
                    UPDATE "Расхождение"
                    SET "ActualValue" = @actualValue,
                        "Comment" = @comment,
                        "ИзменилId" = @userId,
                        "ДатаИзменения" = now()
                    WHERE "Id" = @lineId AND "КодРевизии" = @code
                    RETURNING "Id"
                    """,
                    new { lineId, code, actualValue, comment, userId = UserId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (updated is null)
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionLineResult(RevisionOperationStatus.СтрокаНеНайдена);
            }

            await TouchRevisionAsync(connection, transaction, code, UserId, cancellationToken);
            var line = await GetLineAsync(connection, transaction, lineId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new RevisionLineResult(RevisionOperationStatus.Успех, line);
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    public async Task<RevisionOperationStatus> DeleteLineAsync(
        string code,
        int lineId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var locked = await LockRevisionAsync(connection, transaction, code, cancellationToken);
            if (locked is null)
            {
                await RollbackQuietlyAsync(transaction);
                return RevisionOperationStatus.РевизияНеНайдена;
            }

            if (!IsEditable(locked.Status))
            {
                await RollbackQuietlyAsync(transaction);
                return RevisionOperationStatus.РевизияЗакрыта;
            }

            var deleted = await connection.ExecuteScalarAsync<int?>(
                new CommandDefinition(
                    """
                    DELETE FROM "Расхождение"
                    WHERE "Id" = @lineId AND "КодРевизии" = @code
                    RETURNING "Id"
                    """,
                    new { lineId, code },
                    transaction,
                    cancellationToken: cancellationToken));

            if (deleted is null)
            {
                await RollbackQuietlyAsync(transaction);
                return RevisionOperationStatus.СтрокаНеНайдена;
            }

            await TouchRevisionAsync(connection, transaction, code, UserId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return RevisionOperationStatus.Успех;
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    public async Task<RevisionDetailResult> RefreshAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var locked = await LockRevisionAsync(connection, transaction, code, cancellationToken);
            if (locked is null)
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionDetailResult(RevisionOperationStatus.РевизияНеНайдена);
            }

            if (!IsEditable(locked.Status))
            {
                await RollbackQuietlyAsync(transaction);
                return new RevisionDetailResult(
                    RevisionOperationStatus.РевизияЗакрыта,
                    Message: "Ревизия уже завершена или отменена.");
            }

            var balances = await GetBalancesAsync(
                connection, transaction, locked.СкладId, locked.DateEnd, cancellationToken);

            var existing = (await connection.QueryAsync<RevisionLineKeyRow>(
                new CommandDefinition(
                    """
                    SELECT "Id", "НоменклатураId" FROM "Расхождение"
                    WHERE "КодРевизии" = @code
                    ORDER BY "Id"
                    FOR UPDATE
                    """,
                    new { code },
                    transaction,
                    cancellationToken: cancellationToken))).ToList();

            var updates = existing.Select(line => new
            {
                line.Id,
                Accounting = line.НоменклатураId is int nomId
                    && balances.TryGetValue(nomId, out var qty)
                        ? qty
                        : 0m,
                userId = UserId,
            }).ToArray();

            if (updates.Length > 0)
            {
                await connection.ExecuteAsync(
                    new CommandDefinition(
                        """
                        UPDATE "Расхождение"
                        SET "AccountingValue" = @Accounting,
                            "ИзменилId" = @userId,
                            "ДатаИзменения" = now()
                        WHERE "Id" = @Id
                        """,
                        updates,
                        transaction,
                        cancellationToken: cancellationToken));
            }

            var existingNomenclature = existing
                .Where(x => x.НоменклатураId is not null)
                .Select(x => x.НоменклатураId!.Value)
                .ToHashSet();

            var missing = balances
                .Where(pair => pair.Value != 0 && !existingNomenclature.Contains(pair.Key))
                .Select(pair => new
                {
                    code,
                    type = RevisionType,
                    nomenclatureId = pair.Key,
                    quantity = pair.Value,
                    userId = UserId,
                })
                .ToArray();

            if (missing.Length > 0)
            {
                await connection.ExecuteAsync(
                    new CommandDefinition(
                        """
                        INSERT INTO "Расхождение"
                            ("КодРевизии", "Type", "НоменклатураId",
                             "AccountingValue", "ActualValue", "Comment", "СоздалId")
                        VALUES (@code, @type, @nomenclatureId, @quantity, @quantity, NULL, @userId)
                        """,
                        missing,
                        transaction,
                        cancellationToken: cancellationToken));
            }

            await TouchRevisionAsync(connection, transaction, code, UserId, cancellationToken);
            var detail = await GetDetailAsync(connection, transaction, code, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new RevisionDetailResult(RevisionOperationStatus.Успех, detail);
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    public async Task<CompleteRevisionResult> CompleteAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        await using var connection = PostgresConnections.CreateConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var locked = await LockRevisionAsync(connection, transaction, code, cancellationToken);
            if (locked is null)
            {
                await RollbackQuietlyAsync(transaction);
                return new CompleteRevisionResult(RevisionOperationStatus.РевизияНеНайдена);
            }

            if (locked.Status == CompletedStatus)
            {
                await RollbackQuietlyAsync(transaction);
                return new CompleteRevisionResult(
                    RevisionOperationStatus.РевизияЗакрыта,
                    Message: "Ревизия уже завершена.");
            }

            if (!IsEditable(locked.Status))
            {
                await RollbackQuietlyAsync(transaction);
                return new CompleteRevisionResult(
                    RevisionOperationStatus.РевизияЗакрыта,
                    Message: "Ревизия отменена.");
            }

            var balances = await GetBalancesAsync(
                connection, transaction, locked.СкладId, locked.DateEnd, cancellationToken);

            var lines = (await connection.QueryAsync<CompleteLineRow>(
                new CommandDefinition(
                    """
                    SELECT x."Id",
                           x."НоменклатураId",
                           x."AccountingValue",
                           x."ActualValue",
                           n."Название"
                    FROM "Расхождение" AS x
                    LEFT JOIN "Номенклатура" AS n ON n."Id" = x."НоменклатураId"
                    WHERE x."КодРевизии" = @code
                    ORDER BY x."Id"
                    """,
                    new { code },
                    transaction,
                    cancellationToken: cancellationToken))).ToList();

            var details = new List<string>();
            var lineNomenclatureIds = new HashSet<int>();

            foreach (var line in lines)
            {
                if (line.НоменклатураId is null)
                {
                    details.Add($"Строка #{line.Id}: не указана номенклатура.");
                    continue;
                }

                var nomId = line.НоменклатураId.Value;
                lineNomenclatureIds.Add(nomId);
                var current = balances.GetValueOrDefault(nomId, 0m);
                if (current != line.AccountingValue)
                {
                    var name = string.IsNullOrWhiteSpace(line.Название)
                        ? $"#{nomId}"
                        : line.Название;
                    details.Add(
                        $"{name}: учёт {line.AccountingValue:0.###}, текущий остаток {current:0.###}.");
                }
            }

            var extraBalances = balances
                .Where(pair => pair.Value != 0 && !lineNomenclatureIds.Contains(pair.Key))
                .ToArray();

            if (extraBalances.Length > 0)
            {
                var extraIds = extraBalances.Select(x => x.Key).ToArray();
                var names = (await connection.QueryAsync<NomenclatureNameRow>(
                    new CommandDefinition(
                        "SELECT \"Id\", \"Название\" FROM \"Номенклатура\" WHERE \"Id\" = ANY(@extraIds)",
                        new { extraIds },
                        transaction,
                        cancellationToken: cancellationToken))).ToDictionary(x => x.Id, x => x.Название);

                foreach (var pair in extraBalances)
                {
                    var name = names.GetValueOrDefault(pair.Key, $"#{pair.Key}");
                    details.Add(
                        $"{name}: появился остаток {pair.Value:0.###} вне ведомости.");
                }
            }

            if (details.Count > 0)
            {
                await RollbackQuietlyAsync(transaction);
                return new CompleteRevisionResult(
                    RevisionOperationStatus.ОстатокИзменился,
                    Message: "Остатки изменились после создания ведомости. Пересчитайте остатки и проверьте фактические значения.",
                    Details: details);
            }

            var movementDate = DateTime.SpecifyKind(locked.DateEnd, DateTimeKind.Utc);
            var movementComment = $"Ревизия {locked.Code}";
            if (!string.IsNullOrWhiteSpace(locked.Comment))
            {
                movementComment += $": {locked.Comment.Trim()}";
            }

            if (movementComment.Length > 1000)
            {
                movementComment = movementComment[..1000];
            }

            var receipts = lines
                .Where(line => line.НоменклатураId is not null
                    && line.ActualValue - line.AccountingValue > 0)
                .Select(line => new
                {
                    uetr = locked.UETR,
                    date = movementDate,
                    nomenclatureId = line.НоменклатураId!.Value,
                    warehouseId = locked.СкладId,
                    quantity = line.ActualValue - line.AccountingValue,
                    comment = movementComment,
                    userId = UserId,
                })
                .ToArray();

            var issues = lines
                .Where(line => line.НоменклатураId is not null
                    && line.ActualValue - line.AccountingValue < 0)
                .Select(line => new
                {
                    uetr = locked.UETR,
                    date = movementDate,
                    nomenclatureId = line.НоменклатураId!.Value,
                    warehouseId = locked.СкладId,
                    quantity = -(line.ActualValue - line.AccountingValue),
                    comment = movementComment,
                    userId = UserId,
                })
                .ToArray();

            if (receipts.Length > 0)
            {
                await connection.ExecuteAsync(
                    new CommandDefinition(
                        """
                        INSERT INTO "Приход"
                            ("UETR", "Date", "Type", "ПоставщикId", "КодСделкиПоставщика",
                             "НоменклатураId", "СкладId", "Quantity", "Price", "Sum",
                             "Comment", "СоздалId")
                        VALUES
                            (@uetr, @date, @type, NULL, NULL,
                             @nomenclatureId, @warehouseId, @quantity, 0, 0,
                             @comment, @userId)
                        """,
                        receipts.Select(row => new
                        {
                            row.uetr,
                            row.date,
                            type = AdjustmentType,
                            row.nomenclatureId,
                            row.warehouseId,
                            row.quantity,
                            row.comment,
                            row.userId,
                        }),
                        transaction,
                        cancellationToken: cancellationToken));
            }

            if (issues.Length > 0)
            {
                await connection.ExecuteAsync(
                    new CommandDefinition(
                        """
                        INSERT INTO "Расход"
                            ("UETR", "Date", "Type", "КлиентId", "НакладнаяId",
                             "НоменклатураId", "СкладId", "Quantity", "Price", "Sum",
                             "Comment", "СоздалId")
                        VALUES
                            (@uetr, @date, @type, NULL, NULL,
                             @nomenclatureId, @warehouseId, @quantity, 0, 0,
                             @comment, @userId)
                        """,
                        issues.Select(row => new
                        {
                            row.uetr,
                            row.date,
                            type = AdjustmentType,
                            row.nomenclatureId,
                            row.warehouseId,
                            row.quantity,
                            row.comment,
                            row.userId,
                        }),
                        transaction,
                        cancellationToken: cancellationToken));
            }

            await connection.ExecuteAsync(
                new CommandDefinition(
                    """
                    UPDATE "Ревизия"
                    SET "Status" = @status,
                        "ИзменилId" = @userId,
                        "ДатаИзменения" = now()
                    WHERE "Code" = @code
                    """,
                    new { status = CompletedStatus, userId = UserId, code },
                    transaction,
                    cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);

            return new CompleteRevisionResult(
                RevisionOperationStatus.Успех,
                new CompleteRevisionResultDto
                {
                    Code = locked.Code,
                    Status = CompletedStatus,
                    ReceiptsCreated = receipts.Length,
                    IssuesCreated = issues.Length,
                    ZeroDeltaLines = lines.Count - receipts.Length - issues.Length,
                });
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    private static bool IsEditable(int status) =>
        status is DraftStatus or InWorkStatus;

    private static async Task RollbackQuietlyAsync(NpgsqlTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception exception)
            when (exception is InvalidOperationException or NpgsqlException)
        {
            // Транзакция уже откачена базой (например, триггером).
        }
    }

    private static async Task<RevisionLock?> LockRevisionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string code,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT "Code", "Status", "СкладId", "DateEnd", "UETR", "Comment"
            FROM "Ревизия"
            WHERE "Code" = @code
            FOR UPDATE
            """;

        return await connection.QueryFirstOrDefaultAsync<RevisionLock>(
            new CommandDefinition(
                sql, new { code }, transaction, cancellationToken: cancellationToken));
    }

    private static async Task TouchRevisionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string code,
        string? userId,
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE "Ревизия"
                SET "ИзменилId" = @userId,
                    "ДатаИзменения" = now()
                WHERE "Code" = @code
                """,
                new { userId, code },
                transaction,
                cancellationToken: cancellationToken));
    }

    private static async Task<Dictionary<int, decimal>> GetBalancesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int warehouseId,
        DateTime dateEnd,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH m AS
            (
                SELECT p."НоменклатураId", p."Quantity"
                FROM "Приход" AS p
                WHERE p."СкладId" = @warehouseId
                  AND (p."Date" AT TIME ZONE 'UTC')::date <= @dateEnd
                UNION ALL
                SELECT r."НоменклатураId", -r."Quantity"
                FROM "Расход" AS r
                WHERE r."СкладId" = @warehouseId
                  AND (r."Date" AT TIME ZONE 'UTC')::date <= @dateEnd
            )
            SELECT m."НоменклатураId", sum(m."Quantity")::numeric(18, 3) AS "Quantity"
            FROM m
            GROUP BY m."НоменклатураId"
            HAVING sum(m."Quantity") <> 0
            """;

        var rows = await connection.QueryAsync<BalanceRow>(
            new CommandDefinition(
                sql,
                new { warehouseId, dateEnd = DateOnly.FromDateTime(dateEnd) },
                transaction,
                cancellationToken: cancellationToken));

        return rows.ToDictionary(row => row.НоменклатураId, row => row.Quantity);
    }

    private static async Task<decimal> GetBalanceForNomenclatureAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int warehouseId,
        DateTime dateEnd,
        int nomenclatureId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH m AS
            (
                SELECT p."Quantity"
                FROM "Приход" AS p
                WHERE p."СкладId" = @warehouseId
                  AND p."НоменклатураId" = @nomenclatureId
                  AND (p."Date" AT TIME ZONE 'UTC')::date <= @dateEnd
                UNION ALL
                SELECT -r."Quantity"
                FROM "Расход" AS r
                WHERE r."СкладId" = @warehouseId
                  AND r."НоменклатураId" = @nomenclatureId
                  AND (r."Date" AT TIME ZONE 'UTC')::date <= @dateEnd
            )
            SELECT COALESCE(sum(m."Quantity"), 0)::numeric(18, 3)
            FROM m
            """;

        return await connection.ExecuteScalarAsync<decimal>(
            new CommandDefinition(
                sql,
                new
                {
                    warehouseId,
                    nomenclatureId,
                    dateEnd = DateOnly.FromDateTime(dateEnd),
                },
                transaction,
                cancellationToken: cancellationToken));
    }

    private static async Task<RevisionDetailDto?> GetDetailAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string code,
        CancellationToken cancellationToken)
    {
        const string headerSql = """
            SELECT r."Code",
                   r."Type",
                   r."Status",
                   r."СкладId",
                   s."Название" AS "Склад",
                   r."DateStart",
                   r."DateEnd",
                   r."Comment",
                   r."UETR",
                   (SELECT count(*)::int FROM "Расхождение" AS x
                    WHERE x."КодРевизии" = r."Code") AS "LinesCount",
                   (SELECT count(*)::int FROM "Расхождение" AS x
                    WHERE x."КодРевизии" = r."Code" AND x."Delta" <> 0) AS "NonZeroLines"
            FROM "Ревизия" AS r
            INNER JOIN "Склад" AS s ON s."Id" = r."СкладId"
            WHERE r."Code" = @code
            """;

        var header = await connection.QueryFirstOrDefaultAsync<RevisionDetailDto>(
            new CommandDefinition(
                headerSql, new { code }, transaction, cancellationToken: cancellationToken));

        if (header is null)
        {
            return null;
        }

        const string linesSql = """
            SELECT x."Id",
                   x."НоменклатураId",
                   n."Код",
                   n."Название",
                   COALESCE(e."Сокращение", '') AS "Единица",
                   x."AccountingValue",
                   x."ActualValue",
                   x."Delta",
                   x."Comment"
            FROM "Расхождение" AS x
            LEFT JOIN "Номенклатура" AS n ON n."Id" = x."НоменклатураId"
            LEFT JOIN "ЕдИзмерения" AS e ON e."Id" = n."БазоваяЕдИзмId"
            WHERE x."КодРевизии" = @code
            ORDER BY n."Название" NULLS LAST, x."Id"
            """;

        header.Lines = (await connection.QueryAsync<RevisionLineDto>(
            new CommandDefinition(
                linesSql, new { code }, transaction, cancellationToken: cancellationToken)))
            .ToList();

        return header;
    }

    private static async Task<RevisionLineDto?> GetLineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int lineId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT x."Id",
                   x."НоменклатураId",
                   n."Код",
                   n."Название",
                   COALESCE(e."Сокращение", '') AS "Единица",
                   x."AccountingValue",
                   x."ActualValue",
                   x."Delta",
                   x."Comment"
            FROM "Расхождение" AS x
            LEFT JOIN "Номенклатура" AS n ON n."Id" = x."НоменклатураId"
            LEFT JOIN "ЕдИзмерения" AS e ON e."Id" = n."БазоваяЕдИзмId"
            WHERE x."Id" = @lineId
            """;

        return await connection.QueryFirstOrDefaultAsync<RevisionLineDto>(
            new CommandDefinition(
                sql, new { lineId }, transaction, cancellationToken: cancellationToken));
    }

    private sealed class WarehouseRow
    {
        public int Id { get; set; }
        public string Название { get; set; } = null!;
    }

    private sealed class RevisionLineKeyRow
    {
        public int Id { get; set; }
        public int? НоменклатураId { get; set; }
    }

    private sealed class NomenclatureNameRow
    {
        public int Id { get; set; }
        public string Название { get; set; } = null!;
    }

    private sealed class RevisionLock
    {
        public string Code { get; set; } = null!;
        public int Status { get; set; }
        public int СкладId { get; set; }
        public DateTime DateEnd { get; set; }
        public Guid UETR { get; set; }
        public string? Comment { get; set; }
    }

    private sealed class BalanceRow
    {
        public int НоменклатураId { get; set; }
        public decimal Quantity { get; set; }
    }

    private sealed class CompleteLineRow
    {
        public int Id { get; set; }
        public int? НоменклатураId { get; set; }
        public decimal AccountingValue { get; set; }
        public decimal ActualValue { get; set; }
        public string? Название { get; set; }
    }
}

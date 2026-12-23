using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladDB.Data;
using SkladDB.Models;

namespace SkladApi.Services;

public enum CounterpartyWriteStatus
{
    Ok,
    NotFound,
    ValidationError,
    Conflict,
    SaveFailed,
}

public sealed record CounterpartyWriteResult<T>(
    CounterpartyWriteStatus Status,
    T? Value = default,
    string? Error = null)
{
    public static CounterpartyWriteResult<T> Ok(T value) =>
        new(CounterpartyWriteStatus.Ok, value);

    public static CounterpartyWriteResult<T> NotFound(string error) =>
        new(CounterpartyWriteStatus.NotFound, default, error);

    public static CounterpartyWriteResult<T> Validation(string error) =>
        new(CounterpartyWriteStatus.ValidationError, default, error);

    public static CounterpartyWriteResult<T> Conflict(string error) =>
        new(CounterpartyWriteStatus.Conflict, default, error);

    public static CounterpartyWriteResult<T> SaveFailed(string error) =>
        new(CounterpartyWriteStatus.SaveFailed, default, error);
}

/// <summary>
/// Создание и редактирование карточек клиентов и поставщиков: валидация,
/// нормализация, защита от дублей, аудит. Запись идёт через EF Core, чтобы
/// автоматически заполнялись поля аудита сущности.
/// </summary>
public interface ICounterpartyService
{
    Task<CounterpartyWriteResult<КлиентDto>> CreateClientAsync(
        СохранитьКлиентаDto? dto,
        CancellationToken cancellationToken = default);

    Task<CounterpartyWriteResult<КлиентDto>> UpdateClientAsync(
        int id,
        СохранитьКлиентаDto? dto,
        CancellationToken cancellationToken = default);

    Task<CounterpartyWriteResult<ПоставщикDto>> CreateSupplierAsync(
        СохранитьПоставщикаDto? dto,
        CancellationToken cancellationToken = default);

    Task<CounterpartyWriteResult<ПоставщикDto>> UpdateSupplierAsync(
        int id,
        СохранитьПоставщикаDto? dto,
        CancellationToken cancellationToken = default);

    Task<НастройкиКонтрагентовDto> GetSettingsAsync(
        CancellationToken cancellationToken = default);

    Task<CounterpartyWriteResult<НастройкиКонтрагентовDto>> UpdateSettingsAsync(
        ОбновитьНастройкиКонтрагентовDto? dto,
        CancellationToken cancellationToken = default);
}

public sealed class CounterpartyService : ICounterpartyService
{
    private const int MaxAliasLength = 50;
    private const int MaxFullNameLength = 200;
    private const int MaxPhoneLength = 36;
    private const int MaxCityLength = 100;
    private const int MaxSupplierNameLength = 100;

    // numeric(18,2): 16 цифр до запятой и 2 после.
    private const decimal MaxCreditLimit = 9_999_999_999_999_999.99m;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    private readonly SkladContext _context;
    private readonly IAuditService _auditService;
    private readonly ILogger<CounterpartyService> _logger;

    public CounterpartyService(
        SkladContext context,
        IAuditService auditService,
        ILogger<CounterpartyService> logger)
    {
        _context = context;
        _auditService = auditService;
        _logger = logger;
    }

    public async Task<CounterpartyWriteResult<КлиентDto>> CreateClientAsync(
        СохранитьКлиентаDto? dto,
        CancellationToken cancellationToken = default)
    {
        var (normalized, error) = ValidateClient(dto);

        if (normalized is null)
        {
            return CounterpartyWriteResult<КлиентDto>.Validation(error!);
        }

        if (await ClientAliasExistsAsync(normalized.Псевдоним, null, cancellationToken))
        {
            return CounterpartyWriteResult<КлиентDto>.Conflict(
                $"Клиент с псевдонимом «{normalized.Псевдоним}» уже существует.");
        }

        var entity = new Клиент
        {
            Псевдоним = normalized.Псевдоним,
            Фио = normalized.Фио,
            Телефон = normalized.Телефон,
            Город = normalized.Город,
            ПределКредита = normalized.ПределКредита,
            Активен = normalized.Активен,
        };

        var transaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            _context.Клиенты.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);

            await _auditService.LogChangeAsync(
                AuditEntityTypes.Client,
                entity.Id,
                AuditActions.Create,
                null,
                ClientSnapshot(entity),
                cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return CounterpartyWriteResult<КлиентDto>.Ok(ToDto(entity));
        }
        catch (DbUpdateException exception)
        {
            return MapDbException<КлиентDto>(exception, "клиента");
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    public async Task<CounterpartyWriteResult<КлиентDto>> UpdateClientAsync(
        int id,
        СохранитьКлиентаDto? dto,
        CancellationToken cancellationToken = default)
    {
        var (normalized, error) = ValidateClient(dto);

        if (normalized is null)
        {
            return CounterpartyWriteResult<КлиентDto>.Validation(error!);
        }

        var entity = await _context.Клиенты
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (entity is null)
        {
            return CounterpartyWriteResult<КлиентDto>.NotFound("Клиент не найден.");
        }

        if (await ClientAliasExistsAsync(normalized.Псевдоним, id, cancellationToken))
        {
            return CounterpartyWriteResult<КлиентDto>.Conflict(
                $"Клиент с псевдонимом «{normalized.Псевдоним}» уже существует.");
        }

        var oldSnapshot = ClientSnapshot(entity);

        entity.Псевдоним = normalized.Псевдоним;
        entity.Фио = normalized.Фио;
        entity.Телефон = normalized.Телефон;
        entity.Город = normalized.Город;
        entity.ПределКредита = normalized.ПределКредита;
        entity.Активен = normalized.Активен;

        try
        {
            await _auditService.LogChangeAsync(
                AuditEntityTypes.Client,
                id,
                AuditActions.Update,
                oldSnapshot,
                ClientSnapshot(entity),
                cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);

            return CounterpartyWriteResult<КлиентDto>.Ok(ToDto(entity));
        }
        catch (DbUpdateException exception)
        {
            return MapDbException<КлиентDto>(exception, "клиента");
        }
    }

    public async Task<CounterpartyWriteResult<ПоставщикDto>> CreateSupplierAsync(
        СохранитьПоставщикаDto? dto,
        CancellationToken cancellationToken = default)
    {
        var (normalized, error) = ValidateSupplier(dto);

        if (normalized is null)
        {
            return CounterpartyWriteResult<ПоставщикDto>.Validation(error!);
        }

        if (await SupplierNameExistsAsync(normalized.Название, null, cancellationToken))
        {
            return CounterpartyWriteResult<ПоставщикDto>.Conflict(
                $"Поставщик с названием «{normalized.Название}» уже существует.");
        }

        var entity = new Поставщик
        {
            Название = normalized.Название,
            Город = normalized.Город,
            Телефон = normalized.Телефон,
        };

        var transaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            _context.Поставщики.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);

            await _auditService.LogChangeAsync(
                AuditEntityTypes.Supplier,
                entity.Id,
                AuditActions.Create,
                null,
                SupplierSnapshot(entity),
                cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return CounterpartyWriteResult<ПоставщикDto>.Ok(ToDto(entity));
        }
        catch (DbUpdateException exception)
        {
            return MapDbException<ПоставщикDto>(exception, "поставщика");
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    public async Task<CounterpartyWriteResult<ПоставщикDto>> UpdateSupplierAsync(
        int id,
        СохранитьПоставщикаDto? dto,
        CancellationToken cancellationToken = default)
    {
        var (normalized, error) = ValidateSupplier(dto);

        if (normalized is null)
        {
            return CounterpartyWriteResult<ПоставщикDto>.Validation(error!);
        }

        var entity = await _context.Поставщики
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (entity is null)
        {
            return CounterpartyWriteResult<ПоставщикDto>.NotFound("Поставщик не найден.");
        }

        if (await SupplierNameExistsAsync(normalized.Название, id, cancellationToken))
        {
            return CounterpartyWriteResult<ПоставщикDto>.Conflict(
                $"Поставщик с названием «{normalized.Название}» уже существует.");
        }

        var oldSnapshot = SupplierSnapshot(entity);

        entity.Название = normalized.Название;
        entity.Город = normalized.Город;
        entity.Телефон = normalized.Телефон;

        try
        {
            await _auditService.LogChangeAsync(
                AuditEntityTypes.Supplier,
                id,
                AuditActions.Update,
                oldSnapshot,
                SupplierSnapshot(entity),
                cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);

            return CounterpartyWriteResult<ПоставщикDto>.Ok(ToDto(entity));
        }
        catch (DbUpdateException exception)
        {
            return MapDbException<ПоставщикDto>(exception, "поставщика");
        }
    }

    public async Task<НастройкиКонтрагентовDto> GetSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        var entity = await _context.НастройкиКонтрагентов
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, cancellationToken);

        return entity is null
            ? new НастройкиКонтрагентовDto()
            : new НастройкиКонтрагентовDto
            {
                РазрешитьКлиентов = entity.РазрешитьКлиентов,
                РазрешитьПоставщиков = entity.РазрешитьПоставщиков,
            };
    }

    public async Task<CounterpartyWriteResult<НастройкиКонтрагентовDto>> UpdateSettingsAsync(
        ОбновитьНастройкиКонтрагентовDto? dto,
        CancellationToken cancellationToken = default)
    {
        if (dto?.РазрешитьКлиентов is null || dto.РазрешитьПоставщиков is null)
        {
            return CounterpartyWriteResult<НастройкиКонтрагентовDto>.Validation(
                "Укажите оба флага: разрешение создавать клиентов и поставщиков.");
        }

        var entity = await _context.НастройкиКонтрагентов
            .FirstOrDefaultAsync(x => x.Id == 1, cancellationToken);

        var before = entity is null
            ? new НастройкиКонтрагентовDto()
            : new НастройкиКонтрагентовDto
            {
                РазрешитьКлиентов = entity.РазрешитьКлиентов,
                РазрешитьПоставщиков = entity.РазрешитьПоставщиков,
            };

        if (entity is null)
        {
            entity = new НастройкиКонтрагентов { Id = 1 };
            _context.НастройкиКонтрагентов.Add(entity);
        }

        entity.РазрешитьКлиентов = dto.РазрешитьКлиентов.Value;
        entity.РазрешитьПоставщиков = dto.РазрешитьПоставщиков.Value;

        var after = new НастройкиКонтрагентовDto
        {
            РазрешитьКлиентов = entity.РазрешитьКлиентов,
            РазрешитьПоставщиков = entity.РазрешитьПоставщиков,
        };

        try
        {
            await _auditService.LogChangeAsync(
                AuditEntityTypes.CounterpartySettings,
                entity.Id,
                AuditActions.Update,
                before,
                after,
                cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);

            return CounterpartyWriteResult<НастройкиКонтрагентовDto>.Ok(after);
        }
        catch (DbUpdateException exception)
        {
            var error = PostgresErrors.Find(exception);

            if (error is not null)
            {
                _logger.LogError(
                    exception,
                    "Ошибка БД при сохранении настроек контрагентов");
            }

            return CounterpartyWriteResult<НастройкиКонтрагентовDto>.SaveFailed(
                "Не удалось сохранить настройки.");
        }
    }

    private async Task<bool> ClientAliasExistsAsync(
        string alias,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var key = alias.ToLowerInvariant();

        return await _context.Клиенты.AnyAsync(
            x => x.Псевдоним.Trim().ToLower() == key
                && (excludeId == null || x.Id != excludeId.Value),
            cancellationToken);
    }

    private async Task<bool> SupplierNameExistsAsync(
        string name,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var key = name.ToLowerInvariant();

        return await _context.Поставщики.AnyAsync(
            x => x.Название.Trim().ToLower() == key
                && (excludeId == null || x.Id != excludeId.Value),
            cancellationToken);
    }

    private static (КлиентDto? Value, string? Error) ValidateClient(СохранитьКлиентаDto? dto)
    {
        if (dto is null)
        {
            return (null, "Тело запроса пусто.");
        }

        var alias = NormalizeRequired(dto.Псевдоним);
        if (alias is null)
        {
            return (null, "Укажите псевдоним клиента.");
        }
        if (alias.Length > MaxAliasLength)
        {
            return (null, $"Псевдоним длиннее {MaxAliasLength} символов.");
        }

        var fullName = NormalizeRequired(dto.Фио);
        if (fullName is null)
        {
            return (null, "Укажите ФИО клиента.");
        }
        if (fullName.Length > MaxFullNameLength)
        {
            return (null, $"ФИО длиннее {MaxFullNameLength} символов.");
        }

        var phone = NormalizeRequired(dto.Телефон);
        if (phone is null)
        {
            return (null, "Укажите телефон клиента.");
        }
        if (phone.Length > MaxPhoneLength)
        {
            return (null, $"Телефон длиннее {MaxPhoneLength} символов.");
        }

        var city = NormalizeRequired(dto.Город);
        if (city is null)
        {
            return (null, "Укажите город клиента.");
        }
        if (city.Length > MaxCityLength)
        {
            return (null, $"Город длиннее {MaxCityLength} символов.");
        }

        if (dto.ПределКредита < 0)
        {
            return (null, "Предел кредита не может быть отрицательным.");
        }
        if (dto.ПределКредита > MaxCreditLimit)
        {
            return (null, "Предел кредита слишком большой.");
        }
        if (decimal.Round(dto.ПределКредита, 2) != dto.ПределКредита)
        {
            return (null, "Предел кредита: не более 2 знаков после запятой.");
        }

        return (new КлиентDto
        {
            Псевдоним = alias,
            Фио = fullName,
            Телефон = phone,
            Город = city,
            ПределКредита = dto.ПределКредита,
            Активен = dto.Активен,
        }, null);
    }

    private static (ПоставщикDto? Value, string? Error) ValidateSupplier(
        СохранитьПоставщикаDto? dto)
    {
        if (dto is null)
        {
            return (null, "Тело запроса пусто.");
        }

        var name = NormalizeRequired(dto.Название);
        if (name is null)
        {
            return (null, "Укажите название поставщика.");
        }
        if (name.Length > MaxSupplierNameLength)
        {
            return (null, $"Название длиннее {MaxSupplierNameLength} символов.");
        }

        var city = NormalizeOptional(dto.Город);
        if (city is not null && city.Length > MaxCityLength)
        {
            return (null, $"Город длиннее {MaxCityLength} символов.");
        }

        var phone = NormalizeOptional(dto.Телефон);
        if (phone is not null && phone.Length > MaxPhoneLength)
        {
            return (null, $"Телефон длиннее {MaxPhoneLength} символов.");
        }

        return (new ПоставщикDto
        {
            Название = name,
            Город = city,
            Телефон = phone,
        }, null);
    }

    private static string? NormalizeRequired(string? value)
    {
        var normalized = NormalizeOptional(value);
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Whitespace.Replace(value.Trim(), " ");
    }

    private static КлиентDto ToDto(Клиент entity) => new()
    {
        Id = entity.Id,
        Псевдоним = entity.Псевдоним,
        Фио = entity.Фио,
        Телефон = entity.Телефон,
        Город = entity.Город,
        ПределКредита = entity.ПределКредита,
        Активен = entity.Активен,
    };

    private static ПоставщикDto ToDto(Поставщик entity) => new()
    {
        Id = entity.Id,
        Название = entity.Название,
        Город = entity.Город,
        Телефон = entity.Телефон,
    };

    private static object ClientSnapshot(Клиент entity) => new
    {
        alias = entity.Псевдоним,
        fullName = entity.Фио,
        phone = entity.Телефон,
        city = entity.Город,
        creditLimit = entity.ПределКредита,
        active = entity.Активен,
    };

    private static object SupplierSnapshot(Поставщик entity) => new
    {
        name = entity.Название,
        city = entity.Город,
        phone = entity.Телефон,
    };

    private CounterpartyWriteResult<T> MapDbException<T>(
        DbUpdateException exception,
        string entityName)
    {
        var postgres = PostgresErrors.Find(exception);

        if (postgres is not null && PostgresErrors.IsUniqueViolation(postgres))
        {
            return CounterpartyWriteResult<T>.Conflict(
                $"Контрагент с такими данными уже существует ({entityName}).");
        }

        if (postgres is not null &&
            (PostgresErrors.IsStringTooLong(postgres) || PostgresErrors.IsCheckViolation(postgres)))
        {
            return CounterpartyWriteResult<T>.Validation(
                "Некорректные или слишком длинные данные.");
        }

        _logger.LogError(exception, "Не удалось сохранить {Entity}", entityName);

        return CounterpartyWriteResult<T>.SaveFailed(
            $"Не удалось сохранить {entityName}.");
    }
}

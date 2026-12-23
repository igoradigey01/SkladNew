using System.Net.Mail;
using HRDB.Data;
using HRDB.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladDB.Data;

namespace SkladApi.Services;

public enum UserAdminStatus
{
    Ok,
    NotFound,
    ValidationError,
    Conflict,
    SaveFailed,
}

public sealed record UserAdminResult<T>(
    UserAdminStatus Status,
    T? Value = default,
    string? Error = null)
{
    public static UserAdminResult<T> Ok(T value) =>
        new(UserAdminStatus.Ok, value);

    public static UserAdminResult<T> NotFound(string error) =>
        new(UserAdminStatus.NotFound, default, error);

    public static UserAdminResult<T> Validation(string error) =>
        new(UserAdminStatus.ValidationError, default, error);

    public static UserAdminResult<T> Conflict(string error) =>
        new(UserAdminStatus.Conflict, default, error);

    public static UserAdminResult<T> SaveFailed(string error) =>
        new(UserAdminStatus.SaveFailed, default, error);
}

/// <summary>
/// Управление учётными записями в HRDB: список, создание, смена роли,
/// сброс пароля и блокировка через LockoutEnd. Все операции пишутся в AuditLog.
/// </summary>
public interface IUserAdminService
{
    Task<IReadOnlyList<ПользовательAdminDto>> GetAllAsync(
        CancellationToken cancellationToken = default);

    Task<UserAdminResult<ПользовательAdminDto>> CreateAsync(
        СоздатьПользователяDto? dto,
        CancellationToken cancellationToken = default);

    Task<UserAdminResult<ПользовательAdminDto>> ChangeRoleAsync(
        string id,
        СменитьРольDto? dto,
        string? currentAdminId,
        CancellationToken cancellationToken = default);

    Task<UserAdminResult<ПользовательAdminDto>> ResetPasswordAsync(
        string id,
        СброситьПарольDto? dto,
        CancellationToken cancellationToken = default);

    Task<UserAdminResult<ПользовательAdminDto>> SetStatusAsync(
        string id,
        ИзменитьСтатусDto? dto,
        string? currentAdminId,
        CancellationToken cancellationToken = default);
}

public sealed class UserAdminService : IUserAdminService
{
    private const int MaxLoginLength = 256;
    private const int MaxEmailLength = 256;
    private const int MaxNameLength = 200;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly HRContext _hrContext;
    private readonly SkladContext _skladContext;
    private readonly IAuditService _auditService;
    private readonly EmployeeCardService _employeeCards;
    private readonly ILogger<UserAdminService> _logger;

    public UserAdminService(
        UserManager<ApplicationUser> userManager,
        HRContext hrContext,
        SkladContext skladContext,
        IAuditService auditService,
        EmployeeCardService employeeCards,
        ILogger<UserAdminService> logger)
    {
        _userManager = userManager;
        _hrContext = hrContext;
        _skladContext = skladContext;
        _auditService = auditService;
        _employeeCards = employeeCards;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ПользовательAdminDto>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        var users = await _hrContext.Users
            .AsNoTracking()
            .OrderBy(x => x.UserName)
            .ToListAsync(cancellationToken);

        var result = new List<ПользовательAdminDto>(users.Count);

        foreach (var user in users)
        {
            var roles = await _userManager.GetRolesAsync(user);
            result.Add(ToDto(user, roles));
        }

        return result;
    }

    public async Task<UserAdminResult<ПользовательAdminDto>> CreateAsync(
        СоздатьПользователяDto? dto,
        CancellationToken cancellationToken = default)
    {
        if (dto is null)
        {
            return UserAdminResult<ПользовательAdminDto>.Validation("Тело запроса пусто.");
        }

        var login = dto.Логин?.Trim() ?? string.Empty;
        if (login.Length == 0)
        {
            return UserAdminResult<ПользовательAdminDto>.Validation("Укажите логин.");
        }
        if (login.Length > MaxLoginLength)
        {
            return UserAdminResult<ПользовательAdminDto>.Validation(
                $"Логин длиннее {MaxLoginLength} символов.");
        }

        var email = NormalizeOptional(dto.Email);
        if (email is not null)
        {
            if (email.Length > MaxEmailLength || !MailAddress.TryCreate(email, out _))
            {
                return UserAdminResult<ПользовательAdminDto>.Validation(
                    "Укажите корректный email или оставьте поле пустым.");
            }
        }

        var name = NormalizeOptional(dto.Фио) ?? login;
        if (name.Length > MaxNameLength)
        {
            return UserAdminResult<ПользовательAdminDto>.Validation(
                $"ФИО длиннее {MaxNameLength} символов.");
        }

        var role = dto.Роль?.Trim() ?? string.Empty;
        if (!IsValidRole(role))
        {
            return UserAdminResult<ПользовательAdminDto>.Validation(
                $"Неизвестная роль. Допустимо: {AppRoles.Admin}, {AppRoles.Storekeeper}.");
        }

        if (string.IsNullOrEmpty(dto.Пароль))
        {
            return UserAdminResult<ПользовательAdminDto>.Validation("Укажите пароль.");
        }

        if (await _userManager.FindByNameAsync(login) is not null)
        {
            return UserAdminResult<ПользовательAdminDto>.Conflict(
                $"Пользователь с логином «{login}» уже существует.");
        }

        if (email is not null && await _userManager.FindByEmailAsync(email) is not null)
        {
            return UserAdminResult<ПользовательAdminDto>.Conflict(
                $"Пользователь с email «{email}» уже существует.");
        }

        Сотрудник? createdEmployee = null;
        Сотрудник? employee;

        if (dto.СотрудникId is not null)
        {
            if (dto.СотрудникId <= 0)
            {
                return UserAdminResult<ПользовательAdminDto>.Validation(
                    "Некорректный идентификатор сотрудника.");
            }

            employee = await _employeeCards.FindAsync(dto.СотрудникId.Value, cancellationToken);

            if (employee is null)
            {
                return UserAdminResult<ПользовательAdminDto>.Validation(
                    $"Сотрудник #{dto.СотрудникId} не найден.");
            }

            if (await _employeeCards.IsTakenAsync(employee.Id, cancellationToken))
            {
                return UserAdminResult<ПользовательAdminDto>.Conflict(
                    $"К сотруднику #{employee.Id} уже привязана учётная запись.");
            }
        }
        else
        {
            createdEmployee = await _employeeCards.CreateAsync(name, role, cancellationToken);
            if (createdEmployee is null)
            {
                return UserAdminResult<ПользовательAdminDto>.Validation(
                    "В HRDB нет специальностей: невозможно создать карточку сотрудника.");
            }

            employee = createdEmployee;
        }

        var user = new ApplicationUser
        {
            UserName = login,
            Email = email,
            EmailConfirmed = email is not null,
            Фио = name,
            СотрудникId = employee.Id,
            LockoutEnabled = true,
        };

        var createResult = await _userManager.CreateAsync(user, dto.Пароль);

        if (!createResult.Succeeded)
        {
            if (createdEmployee is not null)
            {
                await TryDeleteEmployeeAsync(createdEmployee, cancellationToken);
            }

            return UserAdminResult<ПользовательAdminDto>.Validation(
                JoinErrors(createResult));
        }

        var roleResult = await _userManager.AddToRoleAsync(user, role);

        if (!roleResult.Succeeded)
        {
            await _userManager.DeleteAsync(user);

            if (createdEmployee is not null)
            {
                await TryDeleteEmployeeAsync(createdEmployee, cancellationToken);
            }

            return UserAdminResult<ПользовательAdminDto>.SaveFailed(JoinErrors(roleResult));
        }

        var roles = new List<string> { role };
        var resultDto = ToDto(user, roles);

        await LogUserChangeAsync(
            user,
            AuditActions.Create,
            null,
            Snapshot(user, roles),
            cancellationToken);

        return UserAdminResult<ПользовательAdminDto>.Ok(resultDto);
    }

    public async Task<UserAdminResult<ПользовательAdminDto>> ChangeRoleAsync(
        string id,
        СменитьРольDto? dto,
        string? currentAdminId,
        CancellationToken cancellationToken = default)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.Роль))
        {
            return UserAdminResult<ПользовательAdminDto>.Validation("Укажите роль.");
        }

        var newRole = dto.Роль.Trim();
        if (!IsValidRole(newRole))
        {
            return UserAdminResult<ПользовательAdminDto>.Validation(
                $"Неизвестная роль. Допустимо: {AppRoles.Admin}, {AppRoles.Storekeeper}.");
        }

        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return UserAdminResult<ПользовательAdminDto>.NotFound("Пользователь не найден.");
        }

        var allRoles = await _userManager.GetRolesAsync(user);
        var currentAppRoles = allRoles
            .Where(r => r == AppRoles.Admin || r == AppRoles.Storekeeper)
            .ToList();

        if (currentAppRoles.Count == 1 &&
            currentAppRoles[0] == newRole &&
            allRoles.Count == 1)
        {
            return UserAdminResult<ПользовательAdminDto>.Ok(ToDto(user, allRoles));
        }

        var wasAdmin = allRoles.Contains(AppRoles.Admin);

        if (wasAdmin && newRole != AppRoles.Admin)
        {
            if (string.Equals(id, currentAdminId, StringComparison.Ordinal))
            {
                return UserAdminResult<ПользовательAdminDto>.Validation(
                    "Нельзя снять роль администратора с самого себя.");
            }

            var admins = await _userManager.GetUsersInRoleAsync(AppRoles.Admin);
            if (admins.Count <= 1)
            {
                return UserAdminResult<ПользовательAdminDto>.Validation(
                    "Нельзя снять роль администратора с последнего администратора.");
            }
        }

        var oldSnapshot = Snapshot(user, allRoles);

        foreach (var role in currentAppRoles.Where(r => r != newRole))
        {
            var remove = await _userManager.RemoveFromRoleAsync(user, role);
            if (!remove.Succeeded)
            {
                return UserAdminResult<ПользовательAdminDto>.SaveFailed(JoinErrors(remove));
            }
        }

        if (!allRoles.Contains(newRole))
        {
            var add = await _userManager.AddToRoleAsync(user, newRole);
            if (!add.Succeeded)
            {
                return UserAdminResult<ПользовательAdminDto>.SaveFailed(JoinErrors(add));
            }
        }

        var rolesAfter = await _userManager.GetRolesAsync(user);
        var resultDto = ToDto(user, rolesAfter);

        await LogUserChangeAsync(
            user,
            AuditActions.Update,
            oldSnapshot,
            Snapshot(user, rolesAfter),
            cancellationToken);

        return UserAdminResult<ПользовательAdminDto>.Ok(resultDto);
    }

    public async Task<UserAdminResult<ПользовательAdminDto>> ResetPasswordAsync(
        string id,
        СброситьПарольDto? dto,
        CancellationToken cancellationToken = default)
    {
        if (dto is null || string.IsNullOrEmpty(dto.НовыйПароль))
        {
            return UserAdminResult<ПользовательAdminDto>.Validation("Укажите новый пароль.");
        }

        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return UserAdminResult<ПользовательAdminDto>.NotFound("Пользователь не найден.");
        }

        var roles = await _userManager.GetRolesAsync(user);
        var oldSnapshot = Snapshot(user, roles);

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var result = await _userManager.ResetPasswordAsync(user, token, dto.НовыйПароль);

        if (!result.Succeeded)
        {
            return UserAdminResult<ПользовательAdminDto>.Validation(JoinErrors(result));
        }

        await LogUserChangeAsync(
            user,
            AuditActions.Update,
            oldSnapshot,
            Snapshot(user, roles, operation: "reset-password"),
            cancellationToken);

        return UserAdminResult<ПользовательAdminDto>.Ok(ToDto(user, roles));
    }

    public async Task<UserAdminResult<ПользовательAdminDto>> SetStatusAsync(
        string id,
        ИзменитьСтатусDto? dto,
        string? currentAdminId,
        CancellationToken cancellationToken = default)
    {
        if (dto?.Заблокирован is null)
        {
            return UserAdminResult<ПользовательAdminDto>.Validation(
                "Укажите статус блокировки.");
        }

        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return UserAdminResult<ПользовательAdminDto>.NotFound("Пользователь не найден.");
        }

        var blocked = dto.Заблокирован.Value;

        if (blocked && string.Equals(id, currentAdminId, StringComparison.Ordinal))
        {
            return UserAdminResult<ПользовательAdminDto>.Validation(
                "Нельзя заблокировать самого себя.");
        }

        var roles = await _userManager.GetRolesAsync(user);
        var wasBlocked = IsBlocked(user);

        if (wasBlocked == blocked)
        {
            return UserAdminResult<ПользовательAdminDto>.Ok(ToDto(user, roles));
        }

        var oldSnapshot = Snapshot(user, roles, blockedOverride: wasBlocked);

        var enable = await _userManager.SetLockoutEnabledAsync(user, true);
        if (!enable.Succeeded)
        {
            return UserAdminResult<ПользовательAdminDto>.SaveFailed(JoinErrors(enable));
        }

        var end = blocked
            ? DateTimeOffset.UtcNow.AddYears(100)
            : (DateTimeOffset?)null;

        var status = await _userManager.SetLockoutEndDateAsync(user, end);
        if (!status.Succeeded)
        {
            return UserAdminResult<ПользовательAdminDto>.SaveFailed(JoinErrors(status));
        }

        if (!blocked)
        {
            await _userManager.ResetAccessFailedCountAsync(user);
        }
        else
        {
            await _userManager.UpdateSecurityStampAsync(user);
        }

        await LogUserChangeAsync(
            user,
            AuditActions.Update,
            oldSnapshot,
            Snapshot(user, roles, blockedOverride: blocked),
            cancellationToken);

        return UserAdminResult<ПользовательAdminDto>.Ok(ToDto(user, roles));
    }

    private async Task LogUserChangeAsync(
        ApplicationUser user,
        string action,
        object? oldValue,
        object? newValue,
        CancellationToken cancellationToken)
    {
        try
        {
            await _auditService.LogChangeAsync(
                AuditEntityTypes.User,
                user.СотрудникId,
                action,
                oldValue,
                newValue,
                cancellationToken);

            await _skladContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Не удалось записать аудит операции с пользователем {EmployeeId}",
                user.СотрудникId);
        }
    }

    private async Task TryDeleteEmployeeAsync(
        Сотрудник employee,
        CancellationToken cancellationToken)
    {
        try
        {
            await _employeeCards.DeleteAsync(employee, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Не удалось удалить карточку сотрудника #{EmployeeId} после ошибки создания пользователя",
                employee.Id);
        }
    }

    private static ПользовательAdminDto ToDto(
        ApplicationUser user,
        IEnumerable<string> roles) => new()
        {
            Id = user.Id,
            Логин = user.UserName ?? string.Empty,
            Имя = string.IsNullOrWhiteSpace(user.Фио)
                ? (user.UserName ?? string.Empty)
                : user.Фио,
            Email = user.Email,
            Роли = roles.ToList(),
            Заблокирован = IsBlocked(user),
            БлокировкаДо = IsBlocked(user) ? user.LockoutEnd : null,
            СотрудникId = user.СотрудникId,
            ДатаСоздания = user.ДатаСоздания,
        };

    private static object Snapshot(
        ApplicationUser user,
        IEnumerable<string> roles,
        string? operation = null,
        bool? blockedOverride = null)
    {
        var blocked = blockedOverride ?? IsBlocked(user);
        var roleList = roles.ToList();

        return new
        {
            userId = user.Id,
            userName = user.UserName,
            login = user.UserName,
            email = user.Email,
            name = user.Фио,
            roles = roleList,
            role = roleList.FirstOrDefault(),
            blocked,
            lockoutEnd = blocked ? user.LockoutEnd : null,
            employeeId = user.СотрудникId,
            operation,
        };
    }

    private static bool IsBlocked(ApplicationUser user) =>
        user.LockoutEnabled &&
        user.LockoutEnd.HasValue &&
        user.LockoutEnd.Value > DateTimeOffset.UtcNow;

    private static bool IsValidRole(string role) =>
        role == AppRoles.Admin || role == AppRoles.Storekeeper;

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string JoinErrors(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(x => x.Description));
}

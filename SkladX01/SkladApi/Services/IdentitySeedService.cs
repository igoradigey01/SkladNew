using HRDB.Data;
using HRDB.Models;
using Microsoft.AspNetCore.Identity;
using SkladDB.Data;

namespace SkladApi.Services;

/// <summary>
/// Идемпотентная инициализация Identity при старте API:
/// создаёт роли «Администратор» и «Кладовщик», а при отсутствии пользователя
/// с ролью — учётную запись по умолчанию (или из переменных окружения
/// SEED_ADMIN_* / SEED_MANAGER_*). Ошибки логируются, старт API не прерывается.
/// </summary>
public sealed class IdentitySeedService
{
    private async Task EnsureRoleAsync(string role, CancellationToken cancellationToken)
    {
        try
        {
            if (await _roleManager.RoleExistsAsync(role))
            {
                return;
            }

            var roleId = role == AppRoles.Admin
                ? "role-administrator"
                : "role-storekeeper";

            var result = await _roleManager.CreateAsync(new IdentityRole
            {
                Id = roleId,
                Name = role,
            });

            if (!result.Succeeded)
            {
                _logger.LogError(
                    "Seed: не удалось создать роль {Role}: {Errors}",
                    role,
                    JoinErrors(result));
                return;
            }

            _logger.LogInformation("Seed: создана роль {Role}.", role);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Seed: ошибка создания роли {Role}", role);
        }
    }

    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly EmployeeCardService _employeeCards;
    private readonly IConfiguration _configuration;
    private readonly IAuditService _auditService;
    private readonly SkladContext _skladContext;
    private readonly ILogger<IdentitySeedService> _logger;

    public IdentitySeedService(
        RoleManager<IdentityRole> roleManager,
        UserManager<ApplicationUser> userManager,
        EmployeeCardService employeeCards,
        IConfiguration configuration,
        IAuditService auditService,
        SkladContext skladContext,
        ILogger<IdentitySeedService> logger)
    {
        _roleManager = roleManager;
        _userManager = userManager;
        _employeeCards = employeeCards;
        _configuration = configuration;
        _auditService = auditService;
        _skladContext = skladContext;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await EnsureRoleAsync(AppRoles.Admin, cancellationToken);
            await EnsureRoleAsync(AppRoles.Storekeeper, cancellationToken);

            await EnsureDefaultUserAsync(
                AppRoles.Admin,
                "admin",
                "admin",
                "SEED_ADMIN_USERNAME",
                "SEED_ADMIN_PASSWORD",
                "SEED_ADMIN_EMAIL",
                cancellationToken);

            await EnsureDefaultUserAsync(
                AppRoles.Storekeeper,
                "manager",
                "manager",
                "SEED_MANAGER_USERNAME",
                "SEED_MANAGER_PASSWORD",
                "SEED_MANAGER_EMAIL",
                cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Seed: не удалось выполнить инициализацию Identity");
        }
    }

    private async Task EnsureDefaultUserAsync(
        string role,
        string defaultLogin,
        string defaultPassword,
        string loginKey,
        string passwordKey,
        string emailKey,
        CancellationToken cancellationToken)
    {
        try
        {
            var existing = await _userManager.GetUsersInRoleAsync(role);
            if (existing.Count > 0)
            {
                return;
            }

            var configuredLogin = _configuration[loginKey];
            var login = string.IsNullOrWhiteSpace(configuredLogin)
                ? defaultLogin
                : configuredLogin.Trim();

            var configuredPassword = _configuration[passwordKey];
            var password = string.IsNullOrEmpty(configuredPassword)
                ? defaultPassword
                : configuredPassword;

            var email = _configuration[emailKey];
            email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();

            if (await _userManager.FindByNameAsync(login) is not null)
            {
                _logger.LogError(
                    "Seed: пользователь {Login} уже существует, но не имеет роли {Role}; " +
                    "учётная запись не создана.",
                    login,
                    role);
                return;
            }

            if (email is not null && await _userManager.FindByEmailAsync(email) is not null)
            {
                _logger.LogError(
                    "Seed: email {Email} уже занят другим пользователем; роль {Role} не создана.",
                    email,
                    role);
                return;
            }

            var employee = await _employeeCards.CreateAsync(login, role, cancellationToken);
            if (employee is null)
            {
                _logger.LogError(
                    "Seed: в HRDB нет специальностей — невозможно создать карточку сотрудника " +
                    "для роли {Role}.",
                    role);
                return;
            }

            var user = new ApplicationUser
            {
                UserName = login,
                Email = email,
                EmailConfirmed = email is not null,
                Фио = login,
                СотрудникId = employee.Id,
                LockoutEnabled = true,
            };

            var createResult = await _userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                _logger.LogError(
                    "Seed: не удалось создать пользователя {Login} с ролью {Role}: {Errors}",
                    login,
                    role,
                    JoinErrors(createResult));

                await TryDeleteEmployeeAsync(employee, cancellationToken);
                return;
            }

            var roleResult = await _userManager.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
            {
                _logger.LogError(
                    "Seed: не удалось назначить роль {Role} пользователю {Login}: {Errors}",
                    role,
                    login,
                    JoinErrors(roleResult));

                await _userManager.DeleteAsync(user);
                await TryDeleteEmployeeAsync(employee, cancellationToken);
                return;
            }

            _logger.LogInformation(
                "Seed: создана учётная запись {Login} с ролью {Role}.",
                login,
                role);

            await LogSeedAuditAsync(user, role, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Seed: ошибка создания учётной записи для роли {Role}",
                role);
        }
    }

    private async Task LogSeedAuditAsync(
        ApplicationUser user,
        string role,
        CancellationToken cancellationToken)
    {
        try
        {
            await _auditService.LogChangeAsync(
                AuditEntityTypes.User,
                user.СотрудникId,
                AuditActions.Create,
                null,
                new
                {
                    userId = user.Id,
                    userName = user.UserName,
                    login = user.UserName,
                    email = user.Email,
                    name = user.Фио,
                    roles = new[] { role },
                    role,
                    blocked = false,
                    employeeId = user.СотрудникId,
                    source = "seed",
                },
                cancellationToken);

            await _skladContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Seed: не удалось записать аудит создания пользователя {Login}",
                user.UserName);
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
                "Seed: не удалось удалить карточку сотрудника #{EmployeeId}",
                employee.Id);
        }
    }

    private static string JoinErrors(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(x => x.Description));
}

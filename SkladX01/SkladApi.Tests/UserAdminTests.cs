using System.Security.Claims;
using System.Text.Json;
using HRDB.Data;
using HRDB.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Services;
using Xunit;

namespace SkladApi.Tests;

/// <summary>
/// Seed ролей/учётных записей по умолчанию и управление пользователями
/// в /api/users: права администратора, запреты self/last-admin, аудит.
/// </summary>
public class UserAdminTests
{
    [Fact]
    public async Task Seed_creates_roles_and_default_accounts_idempotently()
    {
        var (provider, scope) = CreateScope();
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        var seeder = scope.ServiceProvider.GetRequiredService<IdentitySeedService>();

        await seeder.SeedAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var hr = scope.ServiceProvider.GetRequiredService<HRContext>();

        Assert.True(await roleManager.RoleExistsAsync(AppRoles.Admin));
        Assert.True(await roleManager.RoleExistsAsync(AppRoles.Storekeeper));

        var admin = await userManager.FindByNameAsync("admin");
        var manager = await userManager.FindByNameAsync("manager");
        Assert.NotNull(admin);
        Assert.NotNull(manager);
        Assert.True(await userManager.CheckPasswordAsync(admin!, "admin"));
        Assert.True(await userManager.CheckPasswordAsync(manager!, "manager"));
        Assert.Contains(AppRoles.Admin, await userManager.GetRolesAsync(admin!));
        Assert.Contains(AppRoles.Storekeeper, await userManager.GetRolesAsync(manager!));
        Assert.Equal(2, await hr.Сотрудники.CountAsync());
        Assert.True(admin!.LockoutEnabled);

        var managerEmployee = await hr.Сотрудники.SingleAsync(x => x.Id == manager!.СотрудникId);
        var specialty = await hr.Специальности.SingleAsync(x => x.Id == managerEmployee.СпециальностьId);
        Assert.Equal("Кладовщик", specialty.Название);

        var sklad = scope.ServiceProvider.GetRequiredService<SkladContext>();
        var logs = await sklad.AuditLogs.Where(x => x.EntityType == AuditEntityTypes.User).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, x => Assert.Equal(AuditActions.Create, x.Action));
        Assert.All(logs, x => Assert.Contains("seed", x.NewData));

        // Повторный запуск ничего не дублирует.
        await seeder.SeedAsync();
        Assert.Equal(2, await hr.Users.CountAsync());
        Assert.Equal(2, await hr.Сотрудники.CountAsync());
        Assert.Equal(2, await sklad.AuditLogs.CountAsync(x => x.EntityType == AuditEntityTypes.User));

        // Смена пароля администратором не перезаписывается при рестарте.
        var token = await userManager.GeneratePasswordResetTokenAsync(admin!);
        var reset = await userManager.ResetPasswordAsync(admin!, token, "changed-pass");
        Assert.True(reset.Succeeded);

        await seeder.SeedAsync();
        Assert.False(await userManager.CheckPasswordAsync(admin!, "admin"));
        Assert.True(await userManager.CheckPasswordAsync(admin!, "changed-pass"));
    }

    [Fact]
    public async Task Seed_uses_environment_overrides()
    {
        var config = new Dictionary<string, string?>
        {
            ["SEED_ADMIN_USERNAME"] = "root",
            ["SEED_ADMIN_PASSWORD"] = "secret1",
            ["SEED_ADMIN_EMAIL"] = "root@example.test",
            ["SEED_MANAGER_USERNAME"] = "sklad",
            ["SEED_MANAGER_PASSWORD"] = "sklad1",
        };
        var (provider, scope) = CreateScope(config);
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await scope.ServiceProvider.GetRequiredService<IdentitySeedService>().SeedAsync();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await userManager.FindByNameAsync("root");
        var manager = await userManager.FindByNameAsync("sklad");

        Assert.NotNull(admin);
        Assert.NotNull(manager);
        Assert.Equal("root@example.test", admin!.Email);
        Assert.True(await userManager.CheckPasswordAsync(admin, "secret1"));
        Assert.True(await userManager.CheckPasswordAsync(manager!, "sklad1"));
        Assert.Null(await userManager.FindByNameAsync("admin"));
    }

    [Fact]
    public async Task Seed_logs_error_and_does_not_create_when_password_invalid()
    {
        var config = new Dictionary<string, string?>
        {
            ["SEED_ADMIN_PASSWORD"] = "x",
        };
        var (provider, scope) = CreateScope(config);
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await scope.ServiceProvider.GetRequiredService<IdentitySeedService>().SeedAsync();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var hr = scope.ServiceProvider.GetRequiredService<HRContext>();

        Assert.Null(await userManager.FindByNameAsync("admin"));
        Assert.Empty(await userManager.GetUsersInRoleAsync(AppRoles.Admin));
        Assert.False(await hr.Сотрудники.AnyAsync(x => x.Имя == "admin"));
        // Кладовщик с валидным дефолтным паролем при этом создан.
        Assert.NotNull(await userManager.FindByNameAsync("manager"));
    }

    [Fact]
    public async Task Admin_creates_user_with_employee_card_and_audit()
    {
        var (provider, scope) = CreateScope();
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await CreateRolesAsync(scope.ServiceProvider);
        var service = scope.ServiceProvider.GetRequiredService<IUserAdminService>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var hr = scope.ServiceProvider.GetRequiredService<HRContext>();
        var sklad = scope.ServiceProvider.GetRequiredService<SkladContext>();

        var result = await service.CreateAsync(new СоздатьПользователяDto
        {
            Логин = "klad1",
            Email = "klad1@example.test",
            Пароль = "pass",
            Роль = AppRoles.Storekeeper,
            Фио = "Иван Кладовщик",
        });

        Assert.Equal(UserAdminStatus.Ok, result.Status);
        var dto = result.Value!;
        Assert.Equal("klad1", dto.Логин);
        Assert.Equal(["Кладовщик"], dto.Роли);
        Assert.NotNull(dto.СотрудникId);

        var user = await userManager.FindByNameAsync("klad1");
        Assert.NotNull(user);
        Assert.True(await userManager.CheckPasswordAsync(user!, "pass"));
        Assert.True(await userManager.IsInRoleAsync(user!, AppRoles.Storekeeper));

        var employee = await hr.Сотрудники.SingleAsync(x => x.Id == user!.СотрудникId);
        Assert.Equal("Иван Кладовщик", employee.Имя);
        var specialty = await hr.Специальности.SingleAsync(x => x.Id == employee.СпециальностьId);
        Assert.Equal("Кладовщик", specialty.Название);

        var log = await sklad.AuditLogs.SingleAsync(x => x.EntityType == AuditEntityTypes.User);
        Assert.Equal(AuditActions.Create, log.Action);
        Assert.Equal(user!.СотрудникId, log.EntityId);
        using var doc = JsonDocument.Parse(log.NewData!);
        Assert.Equal(user.Id, doc.RootElement.GetProperty("userId").GetString());
        Assert.Equal("klad1", doc.RootElement.GetProperty("login").GetString());
    }

    [Fact]
    public async Task Create_binds_existing_employee_and_rejects_conflicts()
    {
        var (provider, scope) = CreateScope();
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await CreateRolesAsync(scope.ServiceProvider);
        var service = scope.ServiceProvider.GetRequiredService<IUserAdminService>();
        var hr = scope.ServiceProvider.GetRequiredService<HRContext>();

        var employee = new Сотрудник
        {
            Имя = "Пётр Складской",
            СпециальностьId = (await hr.Специальности.FirstAsync()).Id,
        };
        hr.Сотрудники.Add(employee);
        await hr.SaveChangesAsync();

        var first = await service.CreateAsync(new СоздатьПользователяDto
        {
            Логин = "petya",
            Пароль = "1234",
            Роль = AppRoles.Storekeeper,
            СотрудникId = employee.Id,
        });
        Assert.Equal(UserAdminStatus.Ok, first.Status);
        Assert.Equal(employee.Id, first.Value!.СотрудникId);

        var sameEmployee = await service.CreateAsync(new СоздатьПользователяDto
        {
            Логин = "petya2",
            Пароль = "1234",
            Роль = AppRoles.Storekeeper,
            СотрудникId = employee.Id,
        });
        Assert.Equal(UserAdminStatus.Conflict, sameEmployee.Status);

        var duplicateLogin = await service.CreateAsync(new СоздатьПользователяDto
        {
            Логин = "petya",
            Пароль = "1234",
            Роль = AppRoles.Storekeeper,
        });
        Assert.Equal(UserAdminStatus.Conflict, duplicateLogin.Status);

        var badRole = await service.CreateAsync(new СоздатьПользователяDto
        {
            Логин = "other",
            Пароль = "1234",
            Роль = "Директор",
        });
        Assert.Equal(UserAdminStatus.ValidationError, badRole.Status);

        var missingEmployee = await service.CreateAsync(new СоздатьПользователяDto
        {
            Логин = "other",
            Пароль = "1234",
            Роль = AppRoles.Admin,
            СотрудникId = 9999,
        });
        Assert.Equal(UserAdminStatus.ValidationError, missingEmployee.Status);
    }

    [Fact]
    public async Task Change_role_forbids_self_demotion_and_last_admin()
    {
        var (provider, scope) = CreateScope();
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await CreateRolesAsync(scope.ServiceProvider);
        var service = scope.ServiceProvider.GetRequiredService<IUserAdminService>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var admin = await CreateUserViaServiceAsync(
            service, "boss", "4321", AppRoles.Admin);
        var keeper = await CreateUserViaServiceAsync(
            service, "worker", "4321", AppRoles.Storekeeper);

        // Себя разжаловать нельзя, даже если он единственный админ.
        var self = await service.ChangeRoleAsync(
            admin.Id, new СменитьРольDto { Роль = AppRoles.Storekeeper }, admin.Id);
        Assert.Equal(UserAdminStatus.ValidationError, self.Status);
        Assert.Contains("самого себя", self.Error);

        // Последнего админа нельзя разжаловать даже другим запросом.
        var last = await service.ChangeRoleAsync(
            admin.Id, new СменитьРольDto { Роль = AppRoles.Storekeeper }, "someone-else");
        Assert.Equal(UserAdminStatus.ValidationError, last.Status);
        Assert.Contains("последнего", last.Error);

        // Назначить кладовщика администратором можно.
        var promote = await service.ChangeRoleAsync(
            keeper.Id, new СменитьРольDto { Роль = AppRoles.Admin }, admin.Id);
        Assert.Equal(UserAdminStatus.Ok, promote.Status);
        Assert.Contains(AppRoles.Admin, promote.Value!.Роли);
        var promotedUser = await userManager.FindByIdAsync(keeper.Id);
        Assert.NotNull(promotedUser);
        Assert.True(await userManager.IsInRoleAsync(promotedUser!, AppRoles.Admin));

        // Теперь админов двое — снять роль с первого (не себя) можно.
        var secondAdmin = await userManager.FindByIdAsync(keeper.Id);
        var demoteOther = await service.ChangeRoleAsync(
            admin.Id, new СменитьРольDto { Роль = AppRoles.Storekeeper }, secondAdmin!.Id);
        Assert.Equal(UserAdminStatus.Ok, demoteOther.Status);
        Assert.Contains(AppRoles.Storekeeper, demoteOther.Value!.Роли);
    }

    [Fact]
    public async Task Reset_password_changes_password_and_audits_without_secret()
    {
        var (provider, scope) = CreateScope();
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await CreateRolesAsync(scope.ServiceProvider);
        var service = scope.ServiceProvider.GetRequiredService<IUserAdminService>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var sklad = scope.ServiceProvider.GetRequiredService<SkladContext>();

        var keeper = await CreateUserViaServiceAsync(
            service, "worker", "oldpass", AppRoles.Storekeeper);

        var result = await service.ResetPasswordAsync(
            keeper.Id, new СброситьПарольDto { НовыйПароль = "newpass" });

        Assert.Equal(UserAdminStatus.Ok, result.Status);
        var user = await userManager.FindByIdAsync(keeper.Id);
        Assert.NotNull(user);
        Assert.False(await userManager.CheckPasswordAsync(user!, "oldpass"));
        Assert.True(await userManager.CheckPasswordAsync(user!, "newpass"));

        var logs = await sklad.AuditLogs
            .Where(x => x.EntityType == AuditEntityTypes.User)
            .OrderBy(x => x.Id)
            .ToListAsync();
        var log = logs.Last();
        Assert.Equal(AuditActions.Update, log.Action);
        Assert.DoesNotContain("newpass", log.NewData);
        Assert.DoesNotContain("oldpass", log.OldData ?? string.Empty);
        Assert.DoesNotContain("PasswordHash", log.NewData);
        using var doc = JsonDocument.Parse(log.NewData!);
        Assert.Equal(user!.Id, doc.RootElement.GetProperty("userId").GetString());
        Assert.Equal("reset-password", doc.RootElement.GetProperty("operation").GetString());
    }

    [Fact]
    public async Task Status_blocks_and_unblocks_and_forbids_self_block()
    {
        var (provider, scope) = CreateScope();
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await CreateRolesAsync(scope.ServiceProvider);
        var service = scope.ServiceProvider.GetRequiredService<IUserAdminService>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var sklad = scope.ServiceProvider.GetRequiredService<SkladContext>();

        var admin = await CreateUserViaServiceAsync(
            service, "boss", "4321", AppRoles.Admin);
        var keeper = await CreateUserViaServiceAsync(
            service, "worker", "4321", AppRoles.Storekeeper);

        var self = await service.SetStatusAsync(
            admin.Id, new ИзменитьСтатусDto { Заблокирован = true }, admin.Id);
        Assert.Equal(UserAdminStatus.ValidationError, self.Status);
        Assert.Contains("самого себя", self.Error);

        var block = await service.SetStatusAsync(
            keeper.Id, new ИзменитьСтатусDto { Заблокирован = true }, admin.Id);
        Assert.Equal(UserAdminStatus.Ok, block.Status);
        Assert.True(block.Value!.Заблокирован);

        var blockedUser = await userManager.FindByIdAsync(keeper.Id);
        Assert.True(blockedUser!.LockoutEnabled);
        Assert.NotNull(blockedUser.LockoutEnd);
        Assert.True(blockedUser.LockoutEnd > DateTimeOffset.UtcNow.AddYears(50));

        var list = await service.GetAllAsync();
        Assert.True(list.Single(x => x.Id == keeper.Id).Заблокирован);
        Assert.False(list.Single(x => x.Id == admin.Id).Заблокирован);

        var unblock = await service.SetStatusAsync(
            keeper.Id, new ИзменитьСтатусDto { Заблокирован = false }, admin.Id);
        Assert.Equal(UserAdminStatus.Ok, unblock.Status);
        Assert.False(unblock.Value!.Заблокирован);

        var unblockedUser = await userManager.FindByIdAsync(keeper.Id);
        Assert.Null(unblockedUser!.LockoutEnd);

        var logs = await sklad.AuditLogs
            .Where(x => x.EntityType == AuditEntityTypes.User && x.Action == AuditActions.Update)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.Contains("\"blocked\":true", logs[0].NewData);
        Assert.Contains("\"blocked\":false", logs[1].NewData);
    }

    [Fact]
    public async Task Controller_requires_admin_role_and_maps_created()
    {
        var attribute = typeof(UsersController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .Single();
        Assert.Equal(AppRoles.Admin, attribute.Roles);

        var (provider, scope) = CreateScope();
        await using var _ = provider;

        await SeedSpecialtiesAsync(scope.ServiceProvider);
        await CreateRolesAsync(scope.ServiceProvider);
        var service = scope.ServiceProvider.GetRequiredService<IUserAdminService>();
        var controller = new UsersController(service);

        SetUser(controller, null);
        var anonymous = await controller.GetUsers(CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(anonymous.Result);

        SetUser(controller, Principal("keeper-1", AppRoles.Storekeeper));
        var forbidden = await controller.GetUsers(CancellationToken.None);
        var forbiddenResult = Assert.IsType<ObjectResult>(forbidden.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbiddenResult.StatusCode);

        var admin = await CreateUserViaServiceAsync(
            service, "boss", "4321", AppRoles.Admin);
        SetUser(controller, Principal(admin.Id, AppRoles.Admin));

        var created = await controller.CreateUser(
            new СоздатьПользователяDto
            {
                Логин = "worker",
                Пароль = "4321",
                Роль = AppRoles.Storekeeper,
            },
            CancellationToken.None);
        Assert.IsType<CreatedResult>(created.Result);

        var list = await controller.GetUsers(CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(list.Result);
        var users = Assert.IsAssignableFrom<IReadOnlyList<ПользовательAdminDto>>(ok.Value);
        Assert.Equal(2, users.Count);

        var selfDemote = await controller.ChangeRole(
            admin.Id,
            new СменитьРольDto { Роль = AppRoles.Storekeeper },
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(selfDemote.Result);
    }

    // --- Инфраструктура ----------------------------------------------------

    private static (ServiceProvider Provider, IServiceScope Scope) CreateScope(
        Dictionary<string, string?>? config = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(config ?? new Dictionary<string, string?>())
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddDbContext<HRContext>(options =>
            options.UseInMemoryDatabase($"user-hr-{Guid.NewGuid()}"));
        services.AddDbContext<SkladContext>(options =>
            options.UseInMemoryDatabase($"user-sklad-{Guid.NewGuid()}"));
        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                options.SignIn.RequireConfirmedAccount = false;
                options.User.RequireUniqueEmail = false;
                options.Password.RequiredLength = 4;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
            })
            .AddEntityFrameworkStores<HRContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<ICurrentUserService, FakeCurrentUserService>();
        services.AddScoped<IEmployeeContext, FakeEmployeeContext>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<EmployeeCardService>();
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<IdentitySeedService>();

        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();

        return (provider, scope);
    }

    private static async Task SeedSpecialtiesAsync(IServiceProvider services)
    {
        var hr = services.GetRequiredService<HRContext>();
        hr.Специальности.AddRange(
            new Специальность { Название = "Кладовщик" },
            new Специальность { Название = "Мастер участка" });
        await hr.SaveChangesAsync();
    }

    private static async Task CreateRolesAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();

        foreach (var role in new[] { AppRoles.Admin, AppRoles.Storekeeper })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }
    }

    private static async Task<ПользовательAdminDto> CreateUserViaServiceAsync(
        IUserAdminService service,
        string login,
        string password,
        string role)
    {
        var result = await service.CreateAsync(new СоздатьПользователяDto
        {
            Логин = login,
            Пароль = password,
            Роль = role,
        });

        Assert.Equal(UserAdminStatus.Ok, result.Status);
        return result.Value!;
    }

    private static ClaimsPrincipal Principal(string? userId, params string[] roles)
    {
        var claims = new List<Claim>();

        if (!string.IsNullOrEmpty(userId))
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, userId));
            claims.Add(new Claim(ClaimTypes.Name, userId));
        }

        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var identity = claims.Count > 0
            ? new ClaimsIdentity(claims, "TestAuth")
            : new ClaimsIdentity();

        return new ClaimsPrincipal(identity);
    }

    private static void SetUser(UsersController controller, ClaimsPrincipal? principal)
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = principal ?? new ClaimsPrincipal(new ClaimsIdentity()),
            },
        };
    }

    private sealed class FakeCurrentUserService : ICurrentUserService
    {
        public string? UserId => "test-admin";
    }

    private sealed class FakeEmployeeContext : IEmployeeContext
    {
        public Task<EmployeeInfo> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new EmployeeInfo(1, "Тестовый Администратор"));
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;
using SkladDB.Services;
using Xunit;

namespace SkladApi.Tests;

/// <summary>
/// Создание/редактирование контрагентов: матрица прав (администратор всегда,
/// кладовщик — только создание по флагу), валидация, дубли и аудит.
/// </summary>
public class CounterpartyEndpointTests
{
    // --- Права -------------------------------------------------------------

    [Fact]
    public async Task Admin_can_create_and_edit_regardless_of_flags()
    {
        using var context = NewContext();
        SeedSettings(context, clients: false, suppliers: false);
        var access = new CounterpartyAccessService(context);

        var permissions = await access.GetPermissionsAsync(Principal(AppRoles.Admin));

        Assert.True(permissions.Администратор);
        Assert.True(permissions.МожноСоздаватьКлиентов);
        Assert.True(permissions.МожноСоздаватьПоставщиков);
        Assert.True(permissions.МожноРедактироватьКлиентов);
        Assert.True(permissions.МожноРедактироватьПоставщиков);
    }

    [Fact]
    public async Task Storekeeper_can_create_but_never_edit()
    {
        using var context = NewContext();
        var access = new CounterpartyAccessService(context);

        // Строки настроек нет — действуют значения по умолчанию (true).
        var permissions = await access.GetPermissionsAsync(Principal(AppRoles.Storekeeper));

        Assert.False(permissions.Администратор);
        Assert.True(permissions.Кладовщик);
        Assert.True(permissions.МожноСоздаватьКлиентов);
        Assert.True(permissions.МожноСоздаватьПоставщиков);
        Assert.False(permissions.МожноРедактироватьКлиентов);
        Assert.False(permissions.МожноРедактироватьПоставщиков);
    }

    [Fact]
    public async Task Storekeeper_flags_off_deny_creation()
    {
        using var context = NewContext();
        SeedSettings(context, clients: false, suppliers: false);
        var access = new CounterpartyAccessService(context);

        var permissions = await access.GetPermissionsAsync(Principal(AppRoles.Storekeeper));

        Assert.False(permissions.МожноСоздаватьКлиентов);
        Assert.False(permissions.МожноСоздаватьПоставщиков);
    }

    [Fact]
    public async Task Anonymous_and_unknown_role_have_no_permissions()
    {
        using var context = NewContext();
        var access = new CounterpartyAccessService(context);

        var anonymous = await access.GetPermissionsAsync(new ClaimsPrincipal(new ClaimsIdentity()));
        var unknown = await access.GetPermissionsAsync(Principal("Наблюдатель"));

        Assert.False(anonymous.МожноСоздаватьКлиентов);
        Assert.False(await Task.FromResult(access.IsAuthenticated(new ClaimsPrincipal(new ClaimsIdentity()))));
        Assert.False(unknown.МожноСоздаватьПоставщиков);
        Assert.False(unknown.МожноРедактироватьКлиентов);
    }

    // --- Клиенты -----------------------------------------------------------

    [Fact]
    public async Task Admin_creates_client_and_audit_is_written()
    {
        using var context = NewContext();
        var controller = ClientController(context, Principal(AppRoles.Admin));

        var result = await controller.CreateClient(
            new СохранитьКлиентаDto
            {
                Псевдоним = "  Ромашка  ",
                Фио = "  Иванов   Иван ",
                Телефон = " +7 900 000-00-00 ",
                Город = " Туапсе ",
                ПределКредита = 5000m,
                Активен = true,
            },
            CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<КлиентDto>(created.Value);
        Assert.True(dto.Id > 0);
        Assert.Equal("Ромашка", dto.Псевдоним);
        Assert.Equal("Иванов Иван", dto.Фио);
        Assert.Equal("+7 900 000-00-00", dto.Телефон);
        Assert.Equal("Туапсе", dto.Город);

        var entity = await context.Клиенты.SingleAsync(x => x.Id == dto.Id);
        Assert.Equal("user-1", entity.СоздалId);
        Assert.NotEqual(default, entity.ДатаСоздания);

        var log = await context.AuditLogs.SingleAsync();
        Assert.Equal(AuditEntityTypes.Client, log.EntityType);
        Assert.Equal(AuditActions.Create, log.Action);
        Assert.Equal(dto.Id, log.EntityId);
        Assert.Equal("Тестовый Сотрудник", log.ChangedByEmployeeName);
        Assert.Null(log.OldData);
        using var newDoc = System.Text.Json.JsonDocument.Parse(log.NewData!);
        Assert.Equal("Ромашка", newDoc.RootElement.GetProperty("alias").GetString());
    }

    [Fact]
    public async Task Storekeeper_creates_client_when_flag_on()
    {
        using var context = NewContext();
        var controller = ClientController(context, Principal(AppRoles.Storekeeper));

        var result = await controller.CreateClient(ValidClient(), CancellationToken.None);

        Assert.IsType<CreatedAtActionResult>(result.Result);
    }

    [Fact]
    public async Task Storekeeper_cannot_create_client_when_flag_off()
    {
        using var context = NewContext();
        SeedSettings(context, clients: false, suppliers: true);
        var controller = ClientController(context, Principal(AppRoles.Storekeeper));

        var result = await controller.CreateClient(ValidClient(), CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, status.StatusCode);
        Assert.Empty(context.Клиенты);
    }

    [Fact]
    public async Task Anonymous_cannot_create_client()
    {
        using var context = NewContext();
        var controller = ClientController(context, null);

        var result = await controller.CreateClient(ValidClient(), CancellationToken.None);

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
    }

    [Fact]
    public async Task Storekeeper_cannot_edit_client_even_when_flag_on()
    {
        using var context = NewContext();
        var existing = SeedClient(context, "Ромашка");
        var controller = ClientController(context, Principal(AppRoles.Storekeeper));

        var result = await controller.UpdateClient(
            existing.Id, ValidClient(), CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, status.StatusCode);
    }

    [Fact]
    public async Task Admin_updates_client_with_audit()
    {
        using var context = NewContext();
        var existing = SeedClient(context, "Ромашка");
        var controller = ClientController(context, Principal(AppRoles.Admin));
        var dto = ValidClient();
        dto.Фио = "Петров Пётр";
        dto.ПределКредита = 12000m;

        var result = await controller.UpdateClient(existing.Id, dto, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var updated = Assert.IsType<КлиентDto>(ok.Value);
        Assert.Equal(existing.Id, updated.Id);
        Assert.Equal("Петров Пётр", updated.Фио);

        var entity = await context.Клиенты.SingleAsync(x => x.Id == existing.Id);
        Assert.Equal("user-1", entity.ИзменилId);
        Assert.NotNull(entity.ДатаИзменения);

        var log = await context.AuditLogs.SingleAsync();
        Assert.Equal(AuditEntityTypes.Client, log.EntityType);
        Assert.Equal(AuditActions.Update, log.Action);
        using var newDoc = System.Text.Json.JsonDocument.Parse(log.NewData!);
        Assert.Equal("Петров Пётр", newDoc.RootElement.GetProperty("fullName").GetString());
    }

    [Fact]
    public async Task Create_client_rejects_case_insensitive_duplicate()
    {
        using var context = NewContext();
        SeedClient(context, "Ромашка");
        var controller = ClientController(context, Principal(AppRoles.Admin));
        var dto = ValidClient();
        dto.Псевдоним = "  рОмАшКа ";

        var result = await controller.CreateClient(dto, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(1, await context.Клиенты.CountAsync());
    }

    [Fact]
    public async Task Update_client_rejects_duplicate_alias_of_another_client()
    {
        using var context = NewContext();
        SeedClient(context, "Ромашка");
        var second = SeedClient(context, "Лютик");
        var controller = ClientController(context, Principal(AppRoles.Admin));
        var dto = ValidClient();
        dto.Псевдоним = "ромашка";

        var result = await controller.UpdateClient(second.Id, dto, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task Update_client_allows_same_alias_for_itself()
    {
        using var context = NewContext();
        var existing = SeedClient(context, "Ромашка");
        var controller = ClientController(context, Principal(AppRoles.Admin));
        var dto = ValidClient();
        dto.Псевдоним = "ромашка";

        var result = await controller.UpdateClient(existing.Id, dto, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [Fact]
    public async Task Update_missing_client_returns_404()
    {
        using var context = NewContext();
        var controller = ClientController(context, Principal(AppRoles.Admin));

        var result = await controller.UpdateClient(999, ValidClient(), CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Client_requires_alias(string alias)
    {
        using var context = NewContext();
        var controller = ClientController(context, Principal(AppRoles.Admin));
        var dto = ValidClient();
        dto.Псевдоним = alias;

        var result = await controller.CreateClient(dto, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Client_validates_lengths_and_credit_limit()
    {
        using var context = NewContext();
        var controller = ClientController(context, Principal(AppRoles.Admin));

        var longAlias = ValidClient();
        longAlias.Псевдоним = new string('x', 51);
        Assert.IsType<BadRequestObjectResult>(
            (await controller.CreateClient(longAlias, CancellationToken.None)).Result);

        var negative = ValidClient();
        negative.ПределКредита = -1m;
        Assert.IsType<BadRequestObjectResult>(
            (await controller.CreateClient(negative, CancellationToken.None)).Result);

        var tooPrecise = ValidClient();
        tooPrecise.ПределКредита = 10.123m;
        Assert.IsType<BadRequestObjectResult>(
            (await controller.CreateClient(tooPrecise, CancellationToken.None)).Result);

        var tooBig = ValidClient();
        tooBig.ПределКредита = 10_000_000_000_000_000m;
        Assert.IsType<BadRequestObjectResult>(
            (await controller.CreateClient(tooBig, CancellationToken.None)).Result);
    }

    // --- Поставщики --------------------------------------------------------

    [Fact]
    public async Task Admin_creates_supplier_and_audit_is_written()
    {
        using var context = NewContext();
        var controller = SupplierController(context, Principal(AppRoles.Admin));

        var result = await controller.CreateSupplier(
            new СохранитьПоставщикаDto
            {
                Название = "  Смоленск   Опт ",
                Город = "  ",
                Телефон = " 89180000000 ",
            },
            CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<ПоставщикDto>(created.Value);
        Assert.Equal("Смоленск Опт", dto.Название);
        Assert.Null(dto.Город);
        Assert.Equal("89180000000", dto.Телефон);

        var log = await context.AuditLogs.SingleAsync();
        Assert.Equal(AuditEntityTypes.Supplier, log.EntityType);
        Assert.Equal(AuditActions.Create, log.Action);
        Assert.Equal(dto.Id, log.EntityId);
    }

    [Fact]
    public async Task Storekeeper_creates_supplier_when_flag_on_and_denied_when_off()
    {
        using var enabled = NewContext();
        var enabledController = SupplierController(enabled, Principal(AppRoles.Storekeeper));
        var created = await enabledController.CreateSupplier(
            new СохранитьПоставщикаDto { Название = "Брянск" }, CancellationToken.None);
        Assert.IsType<CreatedAtActionResult>(created.Result);

        using var disabled = NewContext();
        SeedSettings(disabled, clients: true, suppliers: false);
        var disabledController = SupplierController(disabled, Principal(AppRoles.Storekeeper));
        var denied = await disabledController.CreateSupplier(
            new СохранитьПоставщикаDto { Название = "Курск" }, CancellationToken.None);
        var status = Assert.IsType<ObjectResult>(denied.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, status.StatusCode);
        Assert.Empty(disabled.Поставщики);
    }

    [Fact]
    public async Task Storekeeper_cannot_edit_supplier()
    {
        using var context = NewContext();
        var existing = SeedSupplier(context, "Брянск");
        var controller = SupplierController(context, Principal(AppRoles.Storekeeper));

        var result = await controller.UpdateSupplier(
            existing.Id,
            new СохранитьПоставщикаDto { Название = "Брянск-2" },
            CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, status.StatusCode);
    }

    [Fact]
    public async Task Admin_updates_supplier_with_audit()
    {
        using var context = NewContext();
        var existing = SeedSupplier(context, "Брянск");
        var controller = SupplierController(context, Principal(AppRoles.Admin));

        var result = await controller.UpdateSupplier(
            existing.Id,
            new СохранитьПоставщикаDto
            {
                Название = "Брянск",
                Город = "Брянск",
                Телефон = "+7 4832 00-00-00",
            },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
        var entity = await context.Поставщики.SingleAsync(x => x.Id == existing.Id);
        Assert.Equal("Брянск", entity.Город);
        Assert.NotNull(entity.ДатаИзменения);

        var log = await context.AuditLogs.SingleAsync();
        Assert.Equal(AuditEntityTypes.Supplier, log.EntityType);
        Assert.Equal(AuditActions.Update, log.Action);
    }

    [Fact]
    public async Task Create_supplier_rejects_case_insensitive_duplicate()
    {
        using var context = NewContext();
        SeedSupplier(context, "Брянск");
        var controller = SupplierController(context, Principal(AppRoles.Admin));

        var result = await controller.CreateSupplier(
            new СохранитьПоставщикаDto { Название = "  брянСК " },
            CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task Supplier_validation_rejects_empty_name_and_long_fields()
    {
        using var context = NewContext();
        var controller = SupplierController(context, Principal(AppRoles.Admin));

        Assert.IsType<BadRequestObjectResult>(
            (await controller.CreateSupplier(
                new СохранитьПоставщикаDto { Название = "   " },
                CancellationToken.None)).Result);

        Assert.IsType<BadRequestObjectResult>(
            (await controller.CreateSupplier(
                new СохранитьПоставщикаDto { Название = new string('x', 101) },
                CancellationToken.None)).Result);

        Assert.IsType<BadRequestObjectResult>(
            (await controller.CreateSupplier(
                new СохранитьПоставщикаDto
                {
                    Название = "Брянск",
                    Город = new string('x', 101),
                },
                CancellationToken.None)).Result);
    }

    // --- Настройки ---------------------------------------------------------

    [Fact]
    public async Task Admin_reads_and_updates_settings_with_audit()
    {
        using var context = NewContext();
        var controller = SettingsController(context, Principal(AppRoles.Admin));

        var initial = await controller.GetSettings(CancellationToken.None);
        var initialDto = Assert.IsType<НастройкиКонтрагентовDto>(
            Assert.IsType<OkObjectResult>(initial.Result).Value);
        Assert.True(initialDto.РазрешитьКлиентов);
        Assert.True(initialDto.РазрешитьПоставщиков);

        var update = await controller.UpdateSettings(
            new ОбновитьНастройкиКонтрагентовDto
            {
                РазрешитьКлиентов = false,
                РазрешитьПоставщиков = true,
            },
            CancellationToken.None);

        var updated = Assert.IsType<НастройкиКонтрагентовDto>(
            Assert.IsType<OkObjectResult>(update.Result).Value);
        Assert.False(updated.РазрешитьКлиентов);
        Assert.True(updated.РазрешитьПоставщиков);

        // Настройки применяются сразу: кладовщик больше не создаёт клиентов.
        var access = new CounterpartyAccessService(context);
        var permissions = await access.GetPermissionsAsync(Principal(AppRoles.Storekeeper));
        Assert.False(permissions.МожноСоздаватьКлиентов);
        Assert.True(permissions.МожноСоздаватьПоставщиков);

        var log = await context.AuditLogs.SingleAsync();
        Assert.Equal(AuditEntityTypes.CounterpartySettings, log.EntityType);
        Assert.Equal(AuditActions.Update, log.Action);
        Assert.Contains("false", log.NewData);
    }

    [Fact]
    public async Task Storekeeper_cannot_read_or_update_settings()
    {
        using var context = NewContext();
        var controller = SettingsController(context, Principal(AppRoles.Storekeeper));

        var get = await controller.GetSettings(CancellationToken.None);
        var put = await controller.UpdateSettings(
            new ОбновитьНастройкиКонтрагентовDto
            {
                РазрешитьКлиентов = false,
                РазрешитьПоставщиков = false,
            },
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(get.Result).StatusCode);
        Assert.Equal(
            StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(put.Result).StatusCode);
        Assert.Empty(context.НастройкиКонтрагентов);
    }

    [Fact]
    public async Task Permissions_endpoint_returns_401_for_anonymous()
    {
        using var context = NewContext();
        var controller = SettingsController(context, null);

        var result = await controller.GetPermissions(CancellationToken.None);

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
    }

    [Fact]
    public async Task Settings_update_requires_both_flags()
    {
        using var context = NewContext();
        var controller = SettingsController(context, Principal(AppRoles.Admin));

        var result = await controller.UpdateSettings(
            new ОбновитьНастройкиКонтрагентовDto { РазрешитьКлиентов = false },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // --- Инфраструктура ----------------------------------------------------

    private static СохранитьКлиентаDto ValidClient() => new()
    {
        Псевдоним = "Ромашка",
        Фио = "Иванов Иван",
        Телефон = "+7 900 000-00-00",
        Город = "Туапсе",
        ПределКредита = 10000m,
        Активен = true,
    };

    private static SkladContext NewContext()
    {
        var options = new DbContextOptionsBuilder<SkladContext>()
            .UseInMemoryDatabase($"counterparty-{Guid.NewGuid()}")
            .Options;

        return new SkladContext(options, new FakeCurrentUserService());
    }

    private static void SeedSettings(
        SkladContext context, bool clients, bool suppliers)
    {
        context.НастройкиКонтрагентов.Add(new НастройкиКонтрагентов
        {
            Id = 1,
            РазрешитьКлиентов = clients,
            РазрешитьПоставщиков = suppliers,
        });
        context.SaveChanges();
    }

    private static Клиент SeedClient(SkladContext context, string alias)
    {
        var entity = new Клиент
        {
            Псевдоним = alias,
            Фио = "Иванов Иван",
            Телефон = "+7 900 000-00-00",
            Город = "Туапсе",
            ПределКредита = 10000m,
            Активен = true,
        };
        context.Клиенты.Add(entity);
        context.SaveChanges();
        return entity;
    }

    private static Поставщик SeedSupplier(SkladContext context, string name)
    {
        var entity = new Поставщик { Название = name };
        context.Поставщики.Add(entity);
        context.SaveChanges();
        return entity;
    }

    private static ClaimsPrincipal Principal(params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "tester") };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static void SetUser(ControllerBase controller, ClaimsPrincipal? principal)
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = principal ?? new ClaimsPrincipal(new ClaimsIdentity()),
            },
        };
    }

    private static IAuditService AuditService(SkladContext context) =>
        new AuditService(context, new FakeEmployeeContext());

    private static КлиентController ClientController(
        SkladContext context, ClaimsPrincipal? principal)
    {
        var access = new CounterpartyAccessService(context);
        var service = new CounterpartyService(
            context, AuditService(context), NullLogger<CounterpartyService>.Instance);

        var controller = new КлиентController(
            null!, null!, null!, null!, null!,
            AuditService(context),
            context,
            NullLogger<КлиентController>.Instance,
            access,
            service);

        SetUser(controller, principal);
        return controller;
    }

    private static ПоставщикController SupplierController(
        SkladContext context, ClaimsPrincipal? principal)
    {
        var access = new CounterpartyAccessService(context);
        var service = new CounterpartyService(
            context, AuditService(context), NullLogger<CounterpartyService>.Instance);

        var controller = new ПоставщикController(
            null!, null!, null!, null!,
            AuditService(context),
            context,
            access,
            service);

        SetUser(controller, principal);
        return controller;
    }

    private static CounterpartySettingsController SettingsController(
        SkladContext context, ClaimsPrincipal? principal)
    {
        var access = new CounterpartyAccessService(context);
        var service = new CounterpartyService(
            context, AuditService(context), NullLogger<CounterpartyService>.Instance);

        var controller = new CounterpartySettingsController(access, service);
        SetUser(controller, principal);
        return controller;
    }

    private sealed class FakeCurrentUserService : ICurrentUserService
    {
        public string? UserId => "user-1";
    }

    private sealed class FakeEmployeeContext : IEmployeeContext
    {
        public Task<EmployeeInfo> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new EmployeeInfo(1, "Тестовый Сотрудник"));
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class RevisionEndpointTests
{
    [Fact]
    public async Task Creates_drafts_and_returns_201()
    {
        var repository = new StubRevisionRepository
        {
            BatchResult = new RevisionBatchResult(
                RevisionOperationStatus.Успех,
                [new RevisionListItemDto { Code = "REV-20261218-0001", СкладId = 1 }]),
        };
        var controller = Create(repository);

        var result = await controller.CreateRevisions(
            new CreateRevisionsRequest
            {
                WarehouseIds = [1],
                DateEnd = new DateTime(2026, 12, 18),
                Comment = "  Плановая  ",
            },
            default);

        var objectResult = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status201Created, objectResult.StatusCode);
        Assert.Equal("Плановая", repository.LastComment);
        Assert.Equal(new DateTime(2026, 12, 18), repository.LastDateStart);
        Assert.Equal(new DateTime(2026, 12, 18), repository.LastDateEnd);
    }

    [Fact]
    public async Task Rejects_empty_or_duplicate_warehouses()
    {
        var controller = Create(new StubRevisionRepository());

        var empty = await controller.CreateRevisions(
            new CreateRevisionsRequest(), default);
        Assert.IsType<BadRequestObjectResult>(empty.Result);

        var duplicate = await controller.CreateRevisions(
            new CreateRevisionsRequest { WarehouseIds = [1, 1] }, default);
        Assert.IsType<BadRequestObjectResult>(duplicate.Result);
    }

    [Fact]
    public async Task Rejects_future_date_end()
    {
        var controller = Create(new StubRevisionRepository());

        var result = await controller.CreateRevisions(
            new CreateRevisionsRequest
            {
                WarehouseIds = [1],
                DateEnd = DateTime.UtcNow.Date.AddDays(1),
            },
            default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Updates_line_and_returns_it()
    {
        var line = new RevisionLineDto
        {
            Id = 7,
            НоменклатураId = 49,
            AccountingValue = 3,
            ActualValue = 5,
            Delta = 2,
        };
        var repository = new StubRevisionRepository
        {
            LineResult = new RevisionLineResult(RevisionOperationStatus.Успех, line),
        };
        var controller = Create(repository);

        var result = await controller.UpdateLine(
            "REV-1", 7, new UpdateRevisionLineRequest { ActualValue = 5 }, default);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(line, ok.Value);
        Assert.Equal(5, repository.LastActualValue);
    }

    [Fact]
    public async Task Returns_409_when_revision_is_closed()
    {
        var repository = new StubRevisionRepository
        {
            LineResult = new RevisionLineResult(
                RevisionOperationStatus.РевизияЗакрыта, Message: "Ревизия уже завершена."),
        };
        var controller = Create(repository);

        var result = await controller.UpdateLine(
            "REV-1", 7, new UpdateRevisionLineRequest { ActualValue = 5 }, default);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task Complete_returns_counts()
    {
        var repository = new StubRevisionRepository
        {
            CompleteResult = new CompleteRevisionResult(
                RevisionOperationStatus.Успех,
                new CompleteRevisionResultDto
                {
                    Code = "REV-1",
                    Status = 3,
                    ReceiptsCreated = 1,
                    IssuesCreated = 2,
                    ZeroDeltaLines = 3,
                }),
        };
        var controller = Create(repository);

        var result = await controller.Complete("REV-1", default);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var payload = Assert.IsType<CompleteRevisionResultDto>(ok.Value);
        Assert.Equal(1, payload.ReceiptsCreated);
        Assert.Equal(2, payload.IssuesCreated);
    }

    [Fact]
    public async Task Complete_returns_409_with_details_when_stock_changed()
    {
        var repository = new StubRevisionRepository
        {
            CompleteResult = new CompleteRevisionResult(
                RevisionOperationStatus.ОстатокИзменился,
                Message: "Остатки изменились.",
                Details: ["Товар: учёт 3, текущий остаток 4."]),
        };
        var controller = Create(repository);

        var result = await controller.Complete("REV-1", default);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("Остатки изменились", conflict.Value!.ToString());
    }

    [Fact]
    public async Task Complete_maps_trigger_rejection_to_400()
    {
        var repository = new StubRevisionRepository
        {
            CompleteException = new PostgresException(
                "51015: Склад закрыт ревизией",
                "P0001",
                "ERROR",
                "P0001"),
        };
        var controller = Create(repository);

        var result = await controller.Complete("REV-1", default);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("51015", badRequest.Value!.ToString());
    }

    [Fact]
    public async Task Add_line_returns_409_for_duplicate()
    {
        var repository = new StubRevisionRepository
        {
            LineResult = new RevisionLineResult(
                RevisionOperationStatus.Дубль, Message: "Позиция уже есть."),
        };
        var controller = Create(repository);

        var result = await controller.AddLine(
            "REV-1", new CreateRevisionLineRequest { НоменклатураId = 49 }, default);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task Stock_returns_rows_or_404()
    {
        var stock = new StubStockRepository(
            new StockResult(true, [new StockRowDto { НоменклатураId = 1, Остаток = 2 }]));
        var controller = CreateStock(stock);

        var ok = await controller.GetStock(1, null, false, default);
        Assert.IsType<OkObjectResult>(ok.Result);

        var missing = CreateStock(new StubStockRepository(new StockResult(false, [])));
        var notFound = await missing.GetStock(99, null, false, default);
        Assert.IsType<NotFoundObjectResult>(notFound.Result);
    }

    [Fact]
    public async Task Draft_endpoints_allow_admin_and_storekeeper()
    {
        foreach (var role in new[] { AppRoles.Admin, AppRoles.Storekeeper })
        {
            var controller = Create(new StubRevisionRepository(), Principal(role));
            var results = await CallStaffEndpoints(controller);
            Assert.All(results, AssertAllowed);
        }
    }

    [Fact]
    public async Task Draft_endpoints_reject_anonymous_with_401()
    {
        var controller = Create(new StubRevisionRepository(), AnonymousPrincipal());
        var results = await CallStaffEndpoints(controller);
        Assert.All(results, result => Assert.IsType<UnauthorizedObjectResult>(result));
    }

    [Fact]
    public async Task Draft_endpoints_reject_unknown_role_with_403()
    {
        var controller = Create(
            new StubRevisionRepository(), Principal("Наблюдатель"));
        var results = await CallStaffEndpoints(controller);
        Assert.All(results, AssertForbidden);
    }

    [Fact]
    public async Task Complete_allows_only_admin()
    {
        var repository = new StubRevisionRepository
        {
            CompleteResult = new CompleteRevisionResult(
                RevisionOperationStatus.Успех,
                new CompleteRevisionResultDto { Code = "REV-1", Status = 3 }),
        };

        var admin = Create(repository, Principal(AppRoles.Admin));
        Assert.IsType<OkObjectResult>((await admin.Complete("REV-1", default)).Result);

        var storekeeper = Create(repository, Principal(AppRoles.Storekeeper));
        var forbidden = await storekeeper.Complete("REV-1", default);
        var forbiddenResult = Assert.IsType<ObjectResult>(forbidden.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbiddenResult.StatusCode);
        Assert.Contains("только администратору", forbiddenResult.Value!.ToString());

        var anonymous = Create(repository, AnonymousPrincipal());
        Assert.IsType<UnauthorizedObjectResult>(
            (await anonymous.Complete("REV-1", default)).Result);

        var unknown = Create(repository, Principal("Наблюдатель"));
        AssertForbidden((await unknown.Complete("REV-1", default)).Result);
    }

    [Fact]
    public async Task Stock_allows_staff_and_rejects_anonymous_and_unknown_role()
    {
        var result = new StockResult(
            true, [new StockRowDto { НоменклатураId = 1, Остаток = 2 }]);

        foreach (var role in new[] { AppRoles.Admin, AppRoles.Storekeeper })
        {
            var allowed = await CreateStock(new StubStockRepository(result), Principal(role))
                .GetStock(1, null, false, default);
            Assert.IsType<OkObjectResult>(allowed.Result);
        }

        var anonymous = await CreateStock(
                new StubStockRepository(result), AnonymousPrincipal())
            .GetStock(1, null, false, default);
        Assert.IsType<UnauthorizedObjectResult>(anonymous.Result);

        var unknown = await CreateStock(
                new StubStockRepository(result), Principal("Наблюдатель"))
            .GetStock(1, null, false, default);
        AssertForbidden(unknown.Result);
    }

    [Fact]
    public void Authorization_attributes_are_configured()
    {
        var controllerAttr = typeof(RevisionController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .Single();
        Assert.Equal(AppRoles.AdminOrStorekeeper, controllerAttr.Roles);

        var completeAttr = typeof(RevisionController)
            .GetMethod(nameof(RevisionController.Complete))!
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .Single();
        Assert.Equal(AppRoles.Admin, completeAttr.Roles);

        var stockAttr = typeof(StockController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .Single();
        Assert.Equal(AppRoles.AdminOrStorekeeper, stockAttr.Roles);
    }

    private static RevisionController Create(
        IRevisionRepository repository,
        ClaimsPrincipal? principal = null)
    {
        var controller = new RevisionController(
            repository, new StubStockRepository(new StockResult(true, [])));
        SetUser(controller, principal ?? Principal(AppRoles.Admin));
        return controller;
    }

    private static StockController CreateStock(
        StubStockRepository repository,
        ClaimsPrincipal? principal = null)
    {
        var controller = new StockController(repository);
        SetUser(controller, principal ?? Principal(AppRoles.Admin));
        return controller;
    }

    private static ClaimsPrincipal Principal(params string[] roles)
    {
        var claims = roles.Select(role => new Claim(ClaimTypes.Role, role));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static ClaimsPrincipal AnonymousPrincipal() =>
        new(new ClaimsIdentity());

    private static void SetUser(ControllerBase controller, ClaimsPrincipal principal)
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal },
        };
    }

    private static async Task<IActionResult?[]> CallStaffEndpoints(
        RevisionController controller)
    {
        var results = new List<IActionResult?>
        {
            (await controller.GetRevisions(null, null, default)).Result,
            (await controller.GetRevision("REV-1", default)).Result,
            (await controller.CreateRevisions(
                new CreateRevisionsRequest { WarehouseIds = [1] }, default)).Result,
            (await controller.AddLine(
                "REV-1", new CreateRevisionLineRequest { НоменклатураId = 1 }, default)).Result,
            (await controller.UpdateLine(
                "REV-1", 1, new UpdateRevisionLineRequest { ActualValue = 1 }, default)).Result,
            await controller.DeleteLine("REV-1", 1, default),
            (await controller.Refresh("REV-1", default)).Result,
        };

        return results.ToArray();
    }

    private static void AssertAllowed(IActionResult? result)
    {
        Assert.IsNotType<UnauthorizedObjectResult>(result);
        var status = (result as ObjectResult)?.StatusCode;
        Assert.NotEqual(StatusCodes.Status401Unauthorized, status);
        Assert.NotEqual(StatusCodes.Status403Forbidden, status);
    }

    private static void AssertForbidden(IActionResult? result)
    {
        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);
    }

    private sealed class StubRevisionRepository : IRevisionRepository
    {
        public RevisionBatchResult BatchResult { get; init; } =
            new(RevisionOperationStatus.Успех, []);

        public RevisionDetailResult DetailResult { get; init; } =
            new(RevisionOperationStatus.РевизияНеНайдена);

        public RevisionLineResult LineResult { get; init; } =
            new(RevisionOperationStatus.РевизияНеНайдена);

        public RevisionOperationStatus DeleteResult { get; init; } =
            RevisionOperationStatus.Успех;

        public CompleteRevisionResult CompleteResult { get; init; } =
            new(RevisionOperationStatus.РевизияНеНайдена);

        public Exception? CompleteException { get; init; }

        public int[]? LastWarehouseIds { get; private set; }
        public DateTime LastDateStart { get; private set; }
        public DateTime LastDateEnd { get; private set; }
        public string? LastComment { get; private set; }
        public decimal LastActualValue { get; private set; }

        public Task<IReadOnlyList<RevisionListItemDto>> GetAllAsync(
            int? warehouseId, int? status, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RevisionListItemDto>>([]);

        public Task<RevisionDetailDto?> GetByCodeAsync(
            string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<RevisionDetailDto?>(null);

        public Task<RevisionBatchResult> CreateAsync(
            IReadOnlyList<int> warehouseIds,
            DateTime dateStart,
            DateTime dateEnd,
            string? comment,
            CancellationToken cancellationToken = default)
        {
            LastWarehouseIds = warehouseIds.ToArray();
            LastDateStart = dateStart;
            LastDateEnd = dateEnd;
            LastComment = comment;
            return Task.FromResult(BatchResult);
        }

        public Task<RevisionLineResult> AddLineAsync(
            string code, int nomenclatureId, string? comment,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(LineResult);

        public Task<RevisionLineResult> UpdateLineAsync(
            string code, int lineId, decimal actualValue, string? comment,
            CancellationToken cancellationToken = default)
        {
            LastActualValue = actualValue;
            return Task.FromResult(LineResult);
        }

        public Task<RevisionOperationStatus> DeleteLineAsync(
            string code, int lineId, CancellationToken cancellationToken = default) =>
            Task.FromResult(DeleteResult);

        public Task<RevisionDetailResult> RefreshAsync(
            string code, CancellationToken cancellationToken = default) =>
            Task.FromResult(DetailResult);

        public Task<CompleteRevisionResult> CompleteAsync(
            string code, CancellationToken cancellationToken = default)
        {
            if (CompleteException is not null)
            {
                throw CompleteException;
            }

            return Task.FromResult(CompleteResult);
        }
    }

    private sealed class StubStockRepository(StockResult result) : IStockRepository
    {
        public Task<StockResult> GetAsync(
            int warehouseId, string? q, bool includeZero,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }
}

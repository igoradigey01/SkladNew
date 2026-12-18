using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Repositories;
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
        var controller = new StockController(stock);

        var ok = await controller.GetStock(1, null, false, default);
        Assert.IsType<OkObjectResult>(ok.Result);

        var missing = new StockController(new StubStockRepository(new StockResult(false, [])));
        var notFound = await missing.GetStock(99, null, false, default);
        Assert.IsType<NotFoundObjectResult>(notFound.Result);
    }

    private static RevisionController Create(IRevisionRepository repository) =>
        new(repository, new StubStockRepository(new StockResult(true, [])));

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

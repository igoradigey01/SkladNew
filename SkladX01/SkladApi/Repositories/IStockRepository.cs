using SkladApi.Dtos;

namespace SkladApi.Repositories;

public interface IStockRepository
{
    Task<StockResult> GetAsync(
        int warehouseId,
        string? q,
        bool includeZero,
        CancellationToken cancellationToken = default);
}

using SkladApi.Dtos;

namespace SkladApi.Repositories;

public interface IRevisionRepository
{
    Task<IReadOnlyList<RevisionListItemDto>> GetAllAsync(
        int? warehouseId,
        int? status,
        CancellationToken cancellationToken = default);

    Task<RevisionDetailDto?> GetByCodeAsync(
        string code,
        CancellationToken cancellationToken = default);

    Task<RevisionBatchResult> CreateAsync(
        IReadOnlyList<int> warehouseIds,
        DateTime dateStart,
        DateTime dateEnd,
        string? comment,
        CancellationToken cancellationToken = default);

    Task<RevisionLineResult> AddLineAsync(
        string code,
        int nomenclatureId,
        string? comment,
        CancellationToken cancellationToken = default);

    Task<RevisionLineResult> UpdateLineAsync(
        string code,
        int lineId,
        decimal actualValue,
        string? comment,
        CancellationToken cancellationToken = default);

    Task<RevisionOperationStatus> DeleteLineAsync(
        string code,
        int lineId,
        CancellationToken cancellationToken = default);

    Task<RevisionDetailResult> RefreshAsync(
        string code,
        CancellationToken cancellationToken = default);

    Task<CompleteRevisionResult> CompleteAsync(
        string code,
        CancellationToken cancellationToken = default);
}

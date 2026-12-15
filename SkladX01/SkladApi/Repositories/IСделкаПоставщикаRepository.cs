using SkladApi.Dtos;

namespace SkladApi.Repositories;

public interface IСделкаПоставщикаRepository
{
    Task<IReadOnlyList<СделкаПоставщикаDto>> GetBySupplierIdAsync(int supplierId);

    Task<СделкаПоставщикаDto> CreateAsync(
        int supplierId,
        DateTime? date,
        string? comment,
        string? number = null);
}

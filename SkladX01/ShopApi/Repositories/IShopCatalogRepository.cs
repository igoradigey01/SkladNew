using ShopApi.Dtos;

namespace ShopApi.Repositories;

/// <summary>
/// Чтение витрины из SkladDB. SkladDB — эталон номенклатуры;
/// магазин показывает только позиции с ПоказыватьВМагазине = 1.
/// </summary>
public interface IShopCatalogRepository
{
    Task<КаталогВитриныDto> GetCatalogAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ТоварВитриныDto>> GetProductsAsync(
        int? categoryId,
        int? groupId,
        string? q,
        int limit,
        CancellationToken cancellationToken = default);

    Task<ТоварВитриныDto?> GetProductAsync(
        int id,
        CancellationToken cancellationToken = default);

    Task<byte[]?> GetPhotoAsync(int id, CancellationToken cancellationToken = default);
}

using ShopApi.Dtos;

namespace ShopApi.Repositories;

/// <summary>
/// Чтение витрины из SkladDB. SkladDB — эталон номенклатуры; магазин показывает
/// только активные позиции с ПоказыватьВМагазине = 1 и Опубликован = 1.
/// </summary>
public interface IShopCatalogRepository
{
    Task<КаталогСайтаDto> GetCategoryTreeAsync(CancellationToken cancellationToken = default);

    Task<СтраницаКатегорииСайтаDto?> GetCategoryAsync(
        string slugOrId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ТоварВитриныСписокDto>> GetProductsAsync(
        int? groupId,
        int? categoryId,
        string? q,
        int limit,
        int offset,
        CancellationToken cancellationToken = default);

    Task<ТоварВитриныDto?> GetProductAsync(
        int id,
        CancellationToken cancellationToken = default);

    Task<ТоварВитриныDto?> GetProductBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ФотоСсылкаDto>> GetPhotosAsync(
        int nomenclatureId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ПроверитьКорзинуТоварDto>> ValidateCartAsync(
        IReadOnlyList<ПроверитьКорзинуСтрокаDto> items,
        CancellationToken cancellationToken = default);
}

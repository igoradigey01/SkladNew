using SkladApi.Dtos;

namespace SkladApi.Repositories;

/// <summary>Последняя закупочная цена позиции для подстановки в приход.</summary>
public interface IPurchasePriceRepository
{
    /// <summary>
    /// Цена последней закупки: сначала у указанного поставщика, затем у любого.
    /// Если приходов нет — цена из карточки номенклатуры.
    /// null — номенклатура не найдена.
    /// </summary>
    Task<LastPurchasePriceDto?> GetLastAsync(
        int nomenclatureId,
        int? supplierId,
        CancellationToken cancellationToken = default);
}

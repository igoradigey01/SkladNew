namespace SkladApi.Dtos;

/// <summary>
/// Последняя закупочная цена номенклатуры: приоритет — текущий поставщик,
/// затем любой другой, затем цена из карточки товара.
/// </summary>
public sealed class LastPurchasePriceDto
{
    public decimal? Price { get; set; }
    public DateTime? Date { get; set; }
    public string? ReceiptNumber { get; set; }
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }

    /// <summary>receipt — из прихода, card — из карточки, none — цены нет.</summary>
    public string Source { get; set; } = "none";
}

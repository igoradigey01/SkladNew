namespace SkladApi.Dtos;

/// <summary>Ответ GET /api/stock.</summary>
public sealed record StockResult(
    bool WarehouseExists,
    IReadOnlyList<StockRowDto> Rows);

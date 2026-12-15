namespace SkladApi.Dtos;

public class CreateDealRequest
{
    /// <summary>
    /// Номер сделки. Пусто — номер выдаст последовательность БД.
    /// Форматы R-000000 и P-000000 зарезервированы за автогенерацией.
    /// </summary>
    public string? Номер { get; set; }

    public DateTime? Дата { get; set; }
    public string? Комментарий { get; set; }
}

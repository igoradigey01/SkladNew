namespace SkladDB.Models;

/// <summary>
/// Оверлей витрины веб-магазина (1:1 к номенклатуре). Наценка — метаданные,
/// цену магазина не меняет (цена берётся из Номенклатура.ЦенаПродажная).
/// </summary>
public class ТоварВитрины
{
    public int НоменклатураId { get; set; }

    public string? SeoОписание { get; set; }

    /// <summary>Торговая наценка (метаданные, на цену витрины не влияет).</summary>
    public decimal? Наценка { get; set; }

    /// <summary>Порядок сортировки в каталоге (меньше — выше).</summary>
    public int Порядок { get; set; }

    public DateTime ДатаСоздания { get; set; }

    public DateTime? ДатаИзменения { get; set; }

    public Номенклатура? Номенклатура { get; set; }
}

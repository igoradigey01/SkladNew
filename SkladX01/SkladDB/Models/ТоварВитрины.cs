namespace SkladDB.Models;

/// <summary>
/// Оверлей витрины веб-магазина (1:1 к номенклатуре). Наценка — метаданные,
/// цену магазина не меняет (цена берётся из Номенклатура.ЦенаПродажная).
/// </summary>
public class ТоварВитрины
{
    public int НоменклатураId { get; set; }

    /// <summary>Прошло модерацию и показывается в магазине.</summary>
    public bool Опубликован { get; set; }

    /// <summary>Название для витрины; пусто — берётся Номенклатура.Название.</summary>
    public string? НазваниеВитрины { get; set; }

    /// <summary>ЧПУ для публичной ссылки. Уникален, если задан.</summary>
    public string? Slug { get; set; }

    /// <summary>Короткое описание для каталога.</summary>
    public string? КраткоеОписание { get; set; }

    /// <summary>Полное описание для страницы товара (plain text).</summary>
    public string? ПолноеОписание { get; set; }

    /// <summary>SEO title; пусто — берётся эффективное название.</summary>
    public string? MetaTitle { get; set; }

    /// <summary>SEO description (историческое имя колонки).</summary>
    public string? SeoОписание { get; set; }

    /// <summary>Торговая наценка (метаданные, на цену витрины не влияет).</summary>
    public decimal? Наценка { get; set; }

    /// <summary>Порядок сортировки в каталоге (меньше — выше).</summary>
    public int Порядок { get; set; }

    /// <summary>
    /// Явная привязка к витринной категории. null — категория берётся
    /// по складской группе товара (КатегорииСайта.СкладскаяГруппаId).
    /// </summary>
    public int? КатегорияСайтаId { get; set; }

    public DateTime ДатаСоздания { get; set; }

    public DateTime? ДатаИзменения { get; set; }

    public Номенклатура? Номенклатура { get; set; }
}

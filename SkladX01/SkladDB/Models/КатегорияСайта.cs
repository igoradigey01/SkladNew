namespace SkladDB.Models;

/// <summary>
/// Витринная категория интернет-магазина. Отдельное дерево от складской
/// классификации «Группа / Тип / Вид»: складская группа лишь задаёт
/// категорию по умолчанию для товаров этой группы.
/// </summary>
public class КатегорияСайта : AuditableEntity
{
    public int Id { get; set; }

    /// <summary>Родительская категория; null — корень.</summary>
    public int? РодительId { get; set; }

    public string Название { get; set; } = null!;

    /// <summary>ЧПУ для публичной ссылки. Уникален.</summary>
    public string Slug { get; set; } = null!;

    /// <summary>Относительный путь к обложке в медиахранилище.</summary>
    public string? ОбложкаПуть { get; set; }

    /// <summary>Порядок среди соседей (меньше — выше).</summary>
    public int Порядок { get; set; }

    /// <summary>Видимость категории и всего её поддерева на сайте.</summary>
    public bool Показывать { get; set; } = true;

    /// <summary>
    /// Складская группа по умолчанию: товары этой группы попадают в категорию,
    /// если у товара нет явной привязки. Не более одной категории на группу.
    /// </summary>
    public int? СкладскаяГруппаId { get; set; }

    public string? MetaTitle { get; set; }

    public string? MetaDescription { get; set; }
}

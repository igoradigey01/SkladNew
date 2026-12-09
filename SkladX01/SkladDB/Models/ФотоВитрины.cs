namespace SkladDB.Models;

/// <summary>
/// Дополнительное фото витрины. Файл лежит на диске, в БД хранится только
/// относительный путь (например, products/154/{guid}.jpg).
/// </summary>
public class ФотоВитрины
{
    public int Id { get; set; }

    public int НоменклатураId { get; set; }

    public string ОтносительныйПуть { get; set; } = null!;

    public string ОригинальноеИмя { get; set; } = null!;

    public string ContentType { get; set; } = null!;

    public string? Alt { get; set; }

    /// <summary>Главное фото позиции. У товара не больше одного.</summary>
    public bool ЭтоГлавное { get; set; }

    public int Порядок { get; set; }

    public DateTime ДатаСоздания { get; set; }

    public DateTime? ДатаИзменения { get; set; }

    public Номенклатура? Номенклатура { get; set; }
}

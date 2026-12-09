namespace SkladDB.Models;

/// <summary>
/// Складское фото номенклатуры (1:1). Заменяет BLOB-колонку Номенклатура.Фото:
/// на диске лежит файл, в БД — только относительный путь.
/// </summary>
public class ФотоНоменклатуры
{
    public int НоменклатураId { get; set; }

    public string ОтносительныйПуть { get; set; } = null!;

    public string? ОригинальноеИмя { get; set; }

    public string? ContentType { get; set; }

    public DateTime ДатаСоздания { get; set; }

    public DateTime? ДатаИзменения { get; set; }

    public Номенклатура? Номенклатура { get; set; }
}

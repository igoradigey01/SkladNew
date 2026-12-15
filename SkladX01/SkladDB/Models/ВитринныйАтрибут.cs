namespace SkladDB.Models;

/// <summary>Словарь атрибутов витрины (цвет, материал, диаметр и т.п.).</summary>
public class ВитринныйАтрибут
{
    public int Id { get; set; }

    public string Название { get; set; } = null!;

    /// <summary>Латинский код для будущих фильтров и URL.</summary>
    public string Код { get; set; } = null!;

    public bool ПоказыватьВФильтрах { get; set; }

    public int Порядок { get; set; }

    public DateTime ДатаСоздания { get; set; }
}

namespace SkladDB.Models;

/// <summary>Дополнительное фото витрины (несколько на одну номенклатуру).</summary>
public class ФотоВитрины
{
    public int Id { get; set; }

    public int НоменклатураId { get; set; }

    public byte[] Данные { get; set; } = [];

    public int Порядок { get; set; }

    public DateTime ДатаСоздания { get; set; }

    public Номенклатура? Номенклатура { get; set; }
}

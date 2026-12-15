namespace SkladDB.Models;

/// <summary>Значение витринного атрибута для конкретной номенклатуры.</summary>
public class ЗначениеВитринногоАтрибута
{
    public int НоменклатураId { get; set; }

    public int АтрибутId { get; set; }

    public string Значение { get; set; } = null!;

    public int Порядок { get; set; }

    public Номенклатура? Номенклатура { get; set; }

    public ВитринныйАтрибут? Атрибут { get; set; }
}

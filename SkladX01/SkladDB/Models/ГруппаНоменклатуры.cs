namespace SkladDB.Models;

/// <summary>
/// Складская группа номенклатуры. EF-модель только для чтения: витринным
/// категориям нужны название и проверка существования группы по умолчанию.
/// Складская классификация по-прежнему ведётся вне EF.
/// </summary>
public class ГруппаНоменклатуры
{
    public int Id { get; set; }

    public string Название { get; set; } = null!;

    public int? РодительId { get; set; }

    public bool Активен { get; set; }
}

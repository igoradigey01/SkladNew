namespace SkladApi.Dtos;

/// <summary>
/// Новая накладная клиента: шапка и строки создаются одной транзакцией.
/// </summary>
public class СоздатьНакладнуюDto
{
    /// <summary>Дата накладной; null — текущая дата сервера.</summary>
    public DateTime? Дата { get; set; }

    public string? Комментарий { get; set; }

    /// <summary>
    /// true — накладная возврата: строки пишутся в Расход с Type = 6
    /// и отрицательными Quantity/Sum.
    /// </summary>
    public bool Возврат { get; set; }

    public List<СоздатьСтрокуНакладнойDto> Строки { get; set; } = [];
}

public class СоздатьСтрокуНакладнойDto
{
    public int НоменклатураId { get; set; }
    public decimal Количество { get; set; }
    public decimal Цена { get; set; }
}

public enum СозданиеНакладнойСтатус
{
    Успех,
    СделкаНеНайдена,
    НоменклатураНеНайдена,
    НетСклада,
}

public sealed record СозданиеНакладнойРезультат(
    СозданиеНакладнойСтатус Статус,
    ОтпущенныйТоварDto? Накладная = null,
    int? НоменклатураId = null);

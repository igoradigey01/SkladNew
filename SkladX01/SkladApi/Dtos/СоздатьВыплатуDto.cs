namespace SkladApi.Dtos;

/// <summary>
/// Выплата поставщику по сделке. Выплата всегда по поставщику
/// (CounterpartyType = 2). OperationType = 2 для выплаты и 1 для возврата
/// денег от поставщика.
/// </summary>
public class СоздатьВыплатуDto
{
    /// <summary>Дата выплаты; null — текущая дата сервера.</summary>
    public DateTime? Дата { get; set; }

    public decimal Сумма { get; set; }

    /// <summary>1 — наличные, 2 — безналичный расчёт, 3 — банковская карта.</summary>
    public int? СпособОплаты { get; set; }

    /// <summary>Номер платёжного поручения или кассового ордера.</summary>
    public string? НомерДокумента { get; set; }

    public string? Комментарий { get; set; }

    /// <summary>
    /// true — возврат денег от поставщика: OperationType = 1 (оплата
    /// получена), сумма остаётся положительной. Обычная выплата — 2.
    /// </summary>
    public bool Возврат { get; set; }
}

public enum СозданиеВыплатыСтатус
{
    Успех,
    СделкаНеНайдена,
}

public sealed record СозданиеВыплатыРезультат(
    СозданиеВыплатыСтатус Статус,
    ОтданныеДеньгиDto? Выплата = null);

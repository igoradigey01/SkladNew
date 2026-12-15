namespace SkladApi.Dtos;

/// <summary>Создание/изменение типа номенклатуры.</summary>
public class ИзменитьТипDto
{
    public string? Название { get; set; }
    public string? Описание { get; set; }
}

/// <summary>Создание/изменение группы номенклатуры.</summary>
public class ИзменитьГруппуDto
{
    public string? Название { get; set; }
    public int? РодительId { get; set; }
}

/// <summary>Создание/изменение вида номенклатуры.</summary>
public class ИзменитьВидDto
{
    public string? Название { get; set; }
    public string? Описание { get; set; }
}

/// <summary>Строка «Карточки товара» для админки (с тип/группа/вид).</summary>
public class НоменклатураАдминDto
{
    public int Id { get; set; }
    public string Код { get; set; } = null!;
    public string? Артикул { get; set; }
    public string Название { get; set; } = null!;
    public int ТипId { get; set; }
    public string? Тип { get; set; }
    public int? ГруппаId { get; set; }
    public string? Группа { get; set; }
    public int? ВидId { get; set; }
    public string? Вид { get; set; }
    public int? БазоваяЕдИзмId { get; set; }
    public string? ЕдИзм { get; set; }
    public decimal? ЦенаЗакупочная { get; set; }
    public decimal? ЦенаПродажная { get; set; }
    public bool ПоказыватьВМагазине { get; set; }
    public bool Опубликован { get; set; }
    public string? Slug { get; set; }
    public bool ЕстьФото { get; set; }
    public bool ЕстьКраткоеОписание { get; set; }
    public DateTime ДатаСоздания { get; set; }
}

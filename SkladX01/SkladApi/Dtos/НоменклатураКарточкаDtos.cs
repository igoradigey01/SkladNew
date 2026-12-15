using System.Text.Json.Serialization;

namespace SkladApi.Dtos;

/// <summary>Полная карточка номенклатуры для админки.</summary>
public class НоменклатураКарточкаDto
{
    public int Id { get; set; }
    public string Код { get; set; } = null!;
    public string? Артикул { get; set; }
    public string Название { get; set; } = null!;
    public string? КраткоеНазвание { get; set; }
    public int? ГруппаId { get; set; }
    public string? Группа { get; set; }
    public int ТипId { get; set; }
    public string? Тип { get; set; }
    public int? ВидНоменклатурыId { get; set; }
    public string? Вид { get; set; }
    /// <summary>null — базовая единица не задана.</summary>
    public int? БазоваяЕдИзмId { get; set; }
    public string? ЕдИзм { get; set; }
    public decimal? ЦенаЗакупочная { get; set; }
    public decimal? ЦенаПродажная { get; set; }
    public decimal? ЦенаОптовая { get; set; }
    public decimal? МинимальныйОстаток { get; set; }
    public decimal? МаксимальныйОстаток { get; set; }
    public int? СрокГодности { get; set; }
    public string? СтранаПроисхождения { get; set; }
    public string? Описание { get; set; }
    public bool Активен { get; set; }
    public bool ПоказыватьВМагазине { get; set; }

    /// <summary>Складское фото: относительный путь для контроллера, наружу не отдаём.</summary>
    [JsonIgnore]
    public string? ФотоОтносительныйПуть { get; set; }

    public string? ФотоУрл { get; set; }

    public IReadOnlyList<ХарактеристикаЗначениеDto> Характеристики { get; set; } = [];

    public DateTime ДатаСоздания { get; set; }
    public DateTime? ДатаИзменения { get; set; }
}

/// <summary>Значение складской характеристики в карточке.</summary>
public class ХарактеристикаЗначениеDto
{
    public int? Id { get; set; }
    public int ХарактеристикаId { get; set; }
    public string? Название { get; set; }
    public string Значение { get; set; } = null!;
}

/// <summary>Полное сохранение карточки (PUT), допускает очистку необязательных полей.</summary>
public class ОбновитьНоменклатуруКарточкуDto
{
    public string? Артикул { get; set; }
    public string? Название { get; set; }
    public string? КраткоеНазвание { get; set; }
    public int? ГруппаId { get; set; }
    public int? ТипId { get; set; }
    public int? ВидНоменклатурыId { get; set; }
    public int? БазоваяЕдИзмId { get; set; }
    public decimal? ЦенаЗакупочная { get; set; }
    public decimal? ЦенаПродажная { get; set; }
    public decimal? ЦенаОптовая { get; set; }
    public decimal? МинимальныйОстаток { get; set; }
    public decimal? МаксимальныйОстаток { get; set; }
    public int? СрокГодности { get; set; }
    public string? СтранаПроисхождения { get; set; }
    public string? Описание { get; set; }
    public bool? Активен { get; set; }
    public bool? ПоказыватьВМагазине { get; set; }

    /// <summary>null — не менять; пустой список — очистить.</summary>
    public List<ХарактеристикаЗначениеDto>? Характеристики { get; set; }
}

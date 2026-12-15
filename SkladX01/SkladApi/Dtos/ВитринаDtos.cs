namespace SkladApi.Dtos;

/// <summary>Сохранение витринного представления позиции (админка).</summary>
public class ОбновитьВитринуDto
{
    public bool? Опубликован { get; set; }

    public string? НазваниеВитрины { get; set; }

    public string? Slug { get; set; }

    public string? КраткоеОписание { get; set; }

    public string? ПолноеОписание { get; set; }

    public string? MetaTitle { get; set; }

    /// <summary>SEO description (историческое имя колонки SeoОписание).</summary>
    public string? SeoОписание { get; set; }

    /// <summary>Торговая наценка — метаданные, цену витрины не меняет.</summary>
    public decimal? Наценка { get; set; }

    public int? Порядок { get; set; }

    /// <summary>
    /// Явная привязка к витринной категории. null — категория берётся
    /// по складской группе товара.
    /// </summary>
    public int? КатегорияСайтаId { get; set; }

    /// <summary>null — не менять набор; пустой список — очистить.</summary>
    public List<ВитринныйАтрибутDto>? Атрибуты { get; set; }
}

/// <summary>Витринное представление + фото + атрибуты (ответ админке).</summary>
public class ВитринаТоварDto
{
    public int НоменклатураId { get; set; }
    public bool Опубликован { get; set; }
    public string? НазваниеВитрины { get; set; }
    public string? Slug { get; set; }
    public string? КраткоеОписание { get; set; }
    public string? ПолноеОписание { get; set; }
    public string? MetaTitle { get; set; }
    public string? SeoОписание { get; set; }
    public decimal? Наценка { get; set; }
    public int Порядок { get; set; }

    /// <summary>Явная привязка к витринной категории (если задана).</summary>
    public int? КатегорияСайтаId { get; set; }

    /// <summary>Категория, в которую товар попадает по складской группе.</summary>
    public int? АвтоКатегорияId { get; set; }

    public string? АвтоКатегорияНазвание { get; set; }

    /// <summary>
    /// Итоговая категория на сайте: явная привязка или категория по группе.
    /// </summary>
    public string? ЭффективнаяКатегорияНазвание { get; set; }

    /// <summary>Складское фото (fallback витрины), если загружено.</summary>
    public string? СкладскоеФотоУрл { get; set; }

    public IReadOnlyList<ФотоВитриныDto> Фотографии { get; set; } = [];
    public IReadOnlyList<ВитринныйАтрибутDto> Атрибуты { get; set; } = [];
}

public class ФотоВитриныDto
{
    public int Id { get; set; }
    public string Url { get; set; } = null!;
    public string? ОригинальноеИмя { get; set; }
    public string? Alt { get; set; }
    public bool ЭтоГлавное { get; set; }
    public int Порядок { get; set; }
}

/// <summary>Порядок фото: список id → sortOrder и опционально главное фото.</summary>
public class ОбновитьПорядокФотоДто
{
    public List<ПорядокФотоДто> Items { get; set; } = [];
    public int? ГлавноеId { get; set; }
}

public class ПорядокФотоДто
{
    public int Id { get; set; }
    public int Порядок { get; set; }
}

/// <summary>Изменение alt/главного/порядка одного фото.</summary>
public class ОбновитьФотоДто
{
    public string? Alt { get; set; }
    public bool? ЭтоГлавное { get; set; }
    public int? Порядок { get; set; }
}

/// <summary>Пара «название — значение» на вкладке характеристик сайта.</summary>
public class ВитринныйАтрибутDto
{
    public int? Id { get; set; }
    public string Название { get; set; } = null!;
    public string? Код { get; set; }
    public string Значение { get; set; } = null!;
    public int Порядок { get; set; }
}

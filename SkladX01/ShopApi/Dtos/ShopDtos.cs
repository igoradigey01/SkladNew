namespace ShopApi.Dtos;

/// <summary>Позиция витрины: только то, что нужно магазину (без склада).</summary>
public class ТоварВитриныDto
{
    public int Id { get; set; }
    public string Название { get; set; } = null!;
    public string? КраткоеНазвание { get; set; }
    public string? Артикул { get; set; }
    public string? Описание { get; set; }

    /// <summary>Розничная цена (Номенклатура.ЦенаПродажная).</summary>
    public decimal? Цена { get; set; }

    public int? КатегорияId { get; set; }
    public int? ГруппаId { get; set; }
    public string? Категория { get; set; }
    public string? Группа { get; set; }
    public string? ЕдИзм { get; set; }

    /// <summary>SEO-описание из витринного оверлея.</summary>
    public string? SeoОписание { get; set; }

    /// <summary>Наценка (метаданные; на цену витрины не влияет).</summary>
    public decimal? Наценка { get; set; }

    /// <summary>Порядок сортировки (витрина, по умолчанию 0).</summary>
    public int Порядок { get; set; }

    public bool ЕстьФото { get; set; }

    /// <summary>Ссылка на изображение или null, если фото нет.</summary>
    public string? ФотоУрл { get; set; }
}

/// <summary>Ссылка на фото позиции витрины.</summary>
public class ФотоСсылкаDto
{
    /// <summary>Id в ФотоВитрины; null — основное фото из Номенклатура.Фото.</summary>
    public int? Id { get; set; }
    public int Порядок { get; set; }
    public string Url { get; set; } = null!;
}

/// <summary>Метаданные фото витрины для построения ссылок.</summary>
public class ФотоВитриныМетаDto
{
    public int Id { get; set; }
    public int Порядок { get; set; }
}

/// <summary>Узел дерева групп номенклатуры.</summary>
public class ГруппаВитриныDto
{
    public int Id { get; set; }
    public string Название { get; set; } = null!;
    public int? РодительId { get; set; }
    public List<ГруппаВитриныDto> Дети { get; set; } = [];
}

/// <summary>Плоская категория номенклатуры.</summary>
public class КатегорияВитриныDto
{
    public int Id { get; set; }
    public string Название { get; set; } = null!;
}

/// <summary>Каталог витрины: дерево групп + категории.</summary>
public class КаталогВитриныDto
{
    public IReadOnlyList<ГруппаВитриныDto> Группы { get; set; } = [];
    public IReadOnlyList<КатегорияВитриныDto> Категории { get; set; } = [];
}

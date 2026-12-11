namespace ShopApi.Dtos;

/// <summary>Позиция в списке витрины (без тяжёлых описаний и атрибутов).</summary>
public class ТоварВитриныСписокDto
{
    public int Id { get; set; }
    public string? Slug { get; set; }
    public string Название { get; set; } = null!;
    public string? КраткоеОписание { get; set; }
    public decimal? Цена { get; set; }
    public int? ГруппаId { get; set; }
    public string? Группа { get; set; }
    public string? ЕдИзм { get; set; }
    public bool ЕстьФото { get; set; }
    public string? ФотоУрл { get; set; }
}

/// <summary>Полная карточка позиции витрины.</summary>
public class ТоварВитриныDto
{
    public int Id { get; set; }
    public string? Slug { get; set; }
    public string Название { get; set; } = null!;
    public string? КраткоеОписание { get; set; }
    public string? ПолноеОписание { get; set; }
    public string? MetaTitle { get; set; }
    public string? MetaDescription { get; set; }
    public decimal? Цена { get; set; }
    public int? ГруппаId { get; set; }
    public string? Группа { get; set; }

    /// <summary>Эффективная витринная категория (явная или по группе).</summary>
    public int? КатегорияId { get; set; }
    public string? Категория { get; set; }
    public string? КатегорияSlug { get; set; }

    public string? ЕдИзм { get; set; }
    public bool ВНаличии { get; set; }
    public decimal Остаток { get; set; }
    public IReadOnlyList<ФотоСсылкаDto> Фотографии { get; set; } = [];
    public IReadOnlyList<АтрибутВитриныDto> Атрибуты { get; set; } = [];
}

/// <summary>Ссылка на фото позиции витрины.</summary>
public class ФотоСсылкаDto
{
    public int? Id { get; set; }
    public string Url { get; set; } = null!;
    public string? Alt { get; set; }
    public bool ЭтоГлавное { get; set; }
    public int Порядок { get; set; }
}

/// <summary>Пара «название — значение» для страницы товара.</summary>
public class АтрибутВитриныDto
{
    public string Название { get; set; } = null!;
    public string Значение { get; set; } = null!;
    public int Порядок { get; set; }
}

/// <summary>Проверка корзины: актуальные цены и наличие.</summary>
public class ПроверитьКорзинуDto
{
    public List<ПроверитьКорзинуСтрокаDto> Items { get; set; } = [];
}

public class ПроверитьКорзинуСтрокаDto
{
    public int ProductId { get; set; }
    public int Quantity { get; set; } = 1;
}

public class ПроверитьКорзинуОтветDto
{
    public List<ПроверитьКорзинуТоварDto> Items { get; set; } = [];
}

public class ПроверитьКорзинуТоварDto
{
    public int ProductId { get; set; }
    public string? Название { get; set; }
    public string? Slug { get; set; }
    public decimal? Цена { get; set; }
    public string? ФотоУрл { get; set; }
    public bool ВНаличии { get; set; }
    public decimal? Остаток { get; set; }
}

/// <summary>Узел публичного дерева витринных категорий.</summary>
public class КатегорияСайтаВитриныDto
{
    public int Id { get; set; }
    public int? РодительId { get; set; }
    public string Название { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public string? ОбложкаУрл { get; set; }
    public int Порядок { get; set; }

    /// <summary>Опубликованные товары в этой категории и подкатегориях.</summary>
    public int КоличествоТоваров { get; set; }

    public List<КатегорияСайтаВитриныDto> Дети { get; set; } = [];
}

/// <summary>Публичное дерево витринных категорий.</summary>
public class КаталогСайтаDto
{
    public IReadOnlyList<КатегорияСайтаВитриныDto> Категории { get; set; } = [];
}

/// <summary>Крошка пути категории для страницы каталога.</summary>
public class КатегорияСайтаХлебнаяКрошкаDto
{
    public int Id { get; set; }
    public string Название { get; set; } = null!;
    public string Slug { get; set; } = null!;
}

/// <summary>Страница категории: сам узел с детьми и путь от корня.</summary>
public class СтраницаКатегорииСайтаDto
{
    public КатегорияСайтаВитриныDto Категория { get; set; } = null!;
    public IReadOnlyList<КатегорияСайтаХлебнаяКрошкаDto> ХлебныеКрошки { get; set; } = [];
}

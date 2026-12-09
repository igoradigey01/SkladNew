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

/// <summary>Узел дерева групп номенклатуры.</summary>
public class ГруппаВитриныDto
{
    public int Id { get; set; }
    public string Название { get; set; } = null!;
    public int? РодительId { get; set; }
    public List<ГруппаВитриныDto> Дети { get; set; } = [];
}

/// <summary>Каталог витрины: дерево групп номенклатуры.</summary>
public class КаталогВитриныDto
{
    public IReadOnlyList<ГруппаВитриныDto> Группы { get; set; } = [];
}

namespace SkladApi.Dtos;

/// <summary>Узел дерева категорий сайта (админка).</summary>
public class КатегорияСайтаDto
{
    public int Id { get; set; }

    public int? РодительId { get; set; }

    public string Название { get; set; } = null!;

    public string Slug { get; set; } = null!;

    public string? ОбложкаУрл { get; set; }

    public int Порядок { get; set; }

    public bool Показывать { get; set; }

    public int? СкладскаяГруппаId { get; set; }

    public string? СкладскаяГруппа { get; set; }

    public string? MetaTitle { get; set; }

    public string? MetaDescription { get; set; }

    /// <summary>Товары в этой категории и подкатегориях (все статусы публикации).</summary>
    public int КоличествоТоваров { get; set; }

    /// <summary>Прямые дочерние категории.</summary>
    public int КоличествоДетей { get; set; }

    /// <summary>0 — корень, 1 — первый уровень вложенности и т. д.</summary>
    public int Уровень { get; set; }
}

/// <summary>Создание и редактирование категории сайта.</summary>
public class ИзменитьКатегориюСайтаDto
{
    public string? Название { get; set; }

    /// <summary>Пусто — сгенерировать из названия и сделать уникальным.</summary>
    public string? Slug { get; set; }

    public int? РодительId { get; set; }

    public int? СкладскаяГруппаId { get; set; }

    public bool? Показывать { get; set; }

    public string? MetaTitle { get; set; }

    public string? MetaDescription { get; set; }
}

/// <summary>Переключение видимости категории.</summary>
public class ИзменитьВидимостьКатегорииDto
{
    public bool Показывать { get; set; }
}

/// <summary>Перемещение категории среди соседей.</summary>
public class ПереместитьКатегориюDto
{
    /// <summary>"вверх" или "вниз".</summary>
    public string? Направление { get; set; }
}

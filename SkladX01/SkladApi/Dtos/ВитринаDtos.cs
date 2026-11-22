namespace SkladApi.Dtos;

/// <summary>Обновление витринного оверлея позиции (фаза 3).</summary>
public class ОбновитьВитринуDto
{
    public string? SeoОписание { get; set; }

    /// <summary>Торговая наценка — метаданные, цену витрины не меняет.</summary>
    public decimal? Наценка { get; set; }

    public int? Порядок { get; set; }
}

/// <summary>Витринный оверлей + фото (ответ админке).</summary>
public class ВитринаТоварDto
{
    public int НоменклатураId { get; set; }
    public string? SeoОписание { get; set; }
    public decimal? Наценка { get; set; }
    public int Порядок { get; set; }
    public IReadOnlyList<ФотоВитриныDto> Фотографии { get; set; } = [];
}

public class ФотоВитриныDto
{
    public int Id { get; set; }
    public int Порядок { get; set; }
    public string Url { get; set; } = null!;
}

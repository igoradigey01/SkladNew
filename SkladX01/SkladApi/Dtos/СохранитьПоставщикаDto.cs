namespace SkladApi.Dtos;

/// <summary>Тело POST/PUT поставщика. Город и телефон необязательны.</summary>
public class СохранитьПоставщикаDto
{
    public string Название { get; set; } = string.Empty;
    public string? Город { get; set; }
    public string? Телефон { get; set; }
}

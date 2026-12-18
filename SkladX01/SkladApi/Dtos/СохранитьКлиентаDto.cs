namespace SkladApi.Dtos;

/// <summary>Тело POST/PUT клиента. Поля соответствуют редактируемым колонкам "Клиент".</summary>
public class СохранитьКлиентаDto
{
    public string Псевдоним { get; set; } = string.Empty;
    public string Фио { get; set; } = string.Empty;
    public string Телефон { get; set; } = string.Empty;
    public string Город { get; set; } = string.Empty;
    public decimal ПределКредита { get; set; } = 10000m;
    public bool Активен { get; set; } = true;
}

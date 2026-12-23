namespace SkladApi.Dtos;

public class НастройкиКонтрагентовDto
{
    public bool РазрешитьКлиентов { get; set; } = true;
    public bool РазрешитьПоставщиков { get; set; } = true;
}

/// <summary>PUT настроек: оба поля обязательны, null означает «не передано».</summary>
public class ОбновитьНастройкиКонтрагентовDto
{
    public bool? РазрешитьКлиентов { get; set; }
    public bool? РазрешитьПоставщиков { get; set; }
}

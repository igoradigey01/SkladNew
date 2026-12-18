namespace SkladApi.Dtos;

public class ВходDto
{
    public string Логин { get; set; } = string.Empty;
    public string Пароль { get; set; } = string.Empty;
}

public class ПользовательDto
{
    public string Id { get; set; } = string.Empty;
    public string Имя { get; set; } = string.Empty;
    public IReadOnlyList<string> Роли { get; set; } = [];
}

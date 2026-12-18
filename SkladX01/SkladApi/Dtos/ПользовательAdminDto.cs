namespace SkladApi.Dtos;

/// <summary>Учётная запись пользователя для раздела /admin/users.</summary>
public class ПользовательAdminDto
{
    public string Id { get; set; } = string.Empty;
    public string Логин { get; set; } = string.Empty;
    public string Имя { get; set; } = string.Empty;
    public string? Email { get; set; }
    public IReadOnlyList<string> Роли { get; set; } = [];
    public bool Заблокирован { get; set; }
    public DateTimeOffset? БлокировкаДо { get; set; }
    public int? СотрудникId { get; set; }
    public DateTime? ДатаСоздания { get; set; }
}

public class СоздатьПользователяDto
{
    public string Логин { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string Пароль { get; set; } = string.Empty;
    public string Роль { get; set; } = string.Empty;
    public string? Фио { get; set; }
    public int? СотрудникId { get; set; }
}

public class СменитьРольDto
{
    public string Роль { get; set; } = string.Empty;
}

public class СброситьПарольDto
{
    public string НовыйПароль { get; set; } = string.Empty;
}

public class ИзменитьСтатусDto
{
    public bool? Заблокирован { get; set; }
}

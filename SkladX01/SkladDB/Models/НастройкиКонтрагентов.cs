namespace SkladDB.Models;

/// <summary>
/// Настройки доступа кладовщика к созданию контрагентов. Строка-синглтон Id = 1.
/// Оба флага по умолчанию включены; администратор может создавать и
/// редактировать контрагентов независимо от флагов.
/// </summary>
public class НастройкиКонтрагентов : AuditableEntity
{
    public int Id { get; set; }
    public bool РазрешитьКлиентов { get; set; } = true;
    public bool РазрешитьПоставщиков { get; set; } = true;
}

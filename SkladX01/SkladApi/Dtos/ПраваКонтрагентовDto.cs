namespace SkladApi.Dtos;

/// <summary>
/// Эффективные права текущего пользователя для UI.
/// Создавать может администратор всегда и кладовщик — по флагу;
/// редактировать существующие карточки может только администратор.
/// </summary>
public class ПраваКонтрагентовDto
{
    public bool Администратор { get; set; }
    public bool Кладовщик { get; set; }
    public bool МожноСоздаватьКлиентов { get; set; }
    public bool МожноСоздаватьПоставщиков { get; set; }
    public bool МожноРедактироватьКлиентов { get; set; }
    public bool МожноРедактироватьПоставщиков { get; set; }
}

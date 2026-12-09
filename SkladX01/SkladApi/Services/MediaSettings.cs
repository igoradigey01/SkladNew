namespace SkladApi.Services;

/// <summary>Настройки файлового хранилища витрины.</summary>
public sealed class MediaSettings
{
    public const string SectionName = "Media";

    /// <summary>Каталог на диске. Относительный путь считается от content root.</summary>
    public string StoragePath { get; set; } = "../media";

    /// <summary>Публичный базовый адрес ShopApi для абсолютных ссылок (необязательно).</summary>
    public string PublicBaseUrl { get; set; } = "";

    public long MaxFileBytes { get; set; } = 8 * 1024 * 1024;

    public int MaxPhotosPerProduct { get; set; } = 10;
}

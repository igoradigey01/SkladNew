namespace ShopApi.Services;

/// <summary>Настройки файлового хранилища, которое раздаёт ShopApi.</summary>
public sealed class MediaOptions
{
    public const string SectionName = "Media";

    /// <summary>Каталог на диске. Относительный путь считается от content root.</summary>
    public string StoragePath { get; set; } = "../media";

    /// <summary>Публичный базовый адрес для абсолютных ссылок (необязательно).</summary>
    public string PublicBaseUrl { get; set; } = "";

    public long MaxFileBytes { get; set; } = 8 * 1024 * 1024;

    public int MaxPhotosPerProduct { get; set; } = 10;

    public string ResolvePhysicalPath(string contentRootPath)
    {
        var configured = string.IsNullOrWhiteSpace(StoragePath) ? "../media" : StoragePath;

        return Path.GetFullPath(
            Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(contentRootPath, configured));
    }

    public string GetPublicUrl(string relativePath)
    {
        var path = relativePath.Replace('\\', '/').TrimStart('/');

        if (string.IsNullOrWhiteSpace(PublicBaseUrl))
        {
            return $"/media/{path}";
        }

        return $"{PublicBaseUrl.TrimEnd('/')}/media/{path}";
    }
}

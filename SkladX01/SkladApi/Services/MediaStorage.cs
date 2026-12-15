using Microsoft.Extensions.Options;

namespace SkladApi.Services;

/// <summary>Метаданные успешно сохранённого файла.</summary>
public sealed record MediaFileInfo(
    string RelativePath,
    string OriginalName,
    string ContentType,
    long Length);

/// <summary>Ошибка валидации загружаемого файла с HTTP-статусом.</summary>
public sealed class MediaValidationException : Exception
{
    public MediaValidationException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }
}

/// <summary>
/// Файловое хранилище изображений витрины. В БД попадает только относительный
/// путь; файлы раскладываются по папкам scope/productId с GUID-именами.
/// </summary>
public sealed class MediaStorage
{
    private static readonly Dictionary<string, (string Extension, string ContentType)> Formats =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["jpeg"] = (".jpg", "image/jpeg"),
            ["png"] = (".png", "image/png"),
            ["webp"] = (".webp", "image/webp"),
        };

    private readonly MediaSettings _settings;
    private readonly ILogger<MediaStorage> _logger;

    public MediaStorage(
        IOptions<MediaSettings> options,
        IWebHostEnvironment environment,
        ILogger<MediaStorage> logger)
    {
        _settings = options.Value;
        _logger = logger;

        var configured = string.IsNullOrWhiteSpace(_settings.StoragePath)
            ? "../media"
            : _settings.StoragePath;

        RootPath = Path.GetFullPath(
            Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(environment.ContentRootPath, configured));

        Directory.CreateDirectory(RootPath);
    }

    public string RootPath { get; }

    public long MaxFileBytes => _settings.MaxFileBytes;

    public int MaxPhotosPerProduct => _settings.MaxPhotosPerProduct;

    /// <summary>Сохраняет изображение и возвращает метаданные для БД.</summary>
    public async Task<MediaFileInfo> SaveAsync(
        IFormFile? file,
        int productId,
        string scope,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new MediaValidationException(
                StatusCodes.Status400BadRequest,
                "Файл изображения не передан.");
        }

        if (file.Length > _settings.MaxFileBytes)
        {
            throw new MediaValidationException(
                StatusCodes.Status413PayloadTooLarge,
                $"Файл больше {_settings.MaxFileBytes / (1024 * 1024)} МБ.");
        }

        var header = new byte[12];

        await using var source = file.OpenReadStream();
        var read = await source.ReadAsync(header, cancellationToken);

        if (read < 2)
        {
            throw new MediaValidationException(
                StatusCodes.Status415UnsupportedMediaType,
                "Файл пуст или слишком мал для изображения.");
        }

        if (!ImageSignature.TryIdentify(header.AsSpan(0, read), out var format, out var error)
            || format is null
            || !Formats.TryGetValue(format, out var targetFormat))
        {
            throw new MediaValidationException(
                StatusCodes.Status415UnsupportedMediaType,
                error ?? "Поддерживаются только JPEG, PNG и WebP.");
        }

        var originalName = NormalizeOriginalName(file.FileName);
        var relativePath = BuildRelativePath(scope, productId, targetFormat.Extension);
        var targetPath = ResolvePhysicalPath(relativePath);
        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new InvalidOperationException("Не удалось определить каталог для файла.");

        Directory.CreateDirectory(directory);

        var tempPath = targetPath + ".tmp";

        try
        {
            await using (var output = File.Create(tempPath))
            {
                await output.WriteAsync(header.AsMemory(0, read), cancellationToken);
                await source.CopyToAsync(output, cancellationToken);

                if (output.Length > _settings.MaxFileBytes)
                {
                    throw new MediaValidationException(
                        StatusCodes.Status413PayloadTooLarge,
                        $"Файл больше {_settings.MaxFileBytes / (1024 * 1024)} МБ.");
                }
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }

        return new MediaFileInfo(
            relativePath,
            originalName,
            targetFormat.ContentType,
            new FileInfo(targetPath).Length);
    }

    /// <summary>Сохраняет готовые байты (миграция старых BLOB).</summary>
    public Task<MediaFileInfo> SaveBytesAsync(
        byte[] bytes,
        string? originalName,
        int productId,
        string scope,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var file = new FormFile(stream, 0, bytes.Length, "file", originalName ?? "photo");

        return SaveAsync(file, productId, scope, cancellationToken);
    }

    /// <summary>Удаляет файл по относительному пути. Ошибки логируются, но не бросаются.</summary>
    public void Delete(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        try
        {
            var path = ResolvePhysicalPath(relativePath);

            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Не удалось удалить файл витрины {RelativePath}",
                relativePath);
        }
    }

    /// <summary>Публичная ссылка на файл (абсолютная или относительная).</summary>
    public string GetPublicUrl(string relativePath)
    {
        var path = relativePath.Replace('\\', '/').TrimStart('/');

        if (string.IsNullOrWhiteSpace(_settings.PublicBaseUrl))
        {
            return $"/media/{path}";
        }

        return $"{_settings.PublicBaseUrl.TrimEnd('/')}/media/{path}";
    }

    /// <summary>Преобразует относительный путь в физический и защищает от выхода за RootPath.</summary>
    public string ResolvePhysicalPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new ArgumentException("Путь к файлу не задан.", nameof(relativePath));
        }

        var normalized = relativePath.Replace('\\', '/').TrimStart('/');

        if (normalized.Split('/').Any(part => part is ".." or "."))
        {
            throw new InvalidOperationException("Недопустимый путь к файлу.");
        }

        var fullPath = Path.GetFullPath(Path.Combine(RootPath, normalized));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!fullPath.StartsWith(
                RootPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                comparison))
        {
            throw new InvalidOperationException("Путь выходит за пределы хранилища.");
        }

        return fullPath;
    }

    private static string BuildRelativePath(string scope, int productId, string extension)
    {
        var safeScope = string.IsNullOrWhiteSpace(scope) ? "products" : scope.Trim();
        return $"{safeScope}/{productId}/{Guid.NewGuid():N}{extension}";
    }

    private static string NormalizeOriginalName(string? fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            name = "photo";
        }

        return name.Length <= 255 ? name : name[..255];
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось удалить временный файл {Path}", path);
        }
    }
}

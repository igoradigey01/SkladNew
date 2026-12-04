using SkladApi.Dtos;

namespace SkladApi.Services;

/// <summary>Проверка настроек LLM, приходящих из админки.</summary>
public static class LlmSettingsValidator
{
    public const int MinTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 300;
    public const int MaxModelLength = 100;
    public const int MaxApiKeyLength = 400;

    public static IReadOnlyList<string> Validate(LlmSettingsUpdateDto request)
    {
        var errors = new List<string>();

        if (request.Local is { } local)
        {
            if (local.Enabled && string.IsNullOrWhiteSpace(local.Model))
            {
                errors.Add("Локальная модель: укажите модель.");
            }

            if ((local.Model ?? string.Empty).Trim().Length > MaxModelLength)
            {
                errors.Add($"Локальная модель: название модели длиннее {MaxModelLength} символов.");
            }

            errors.AddRange(ValidateUrl("Локальная модель", local.BaseUrl, local.Enabled));
            errors.AddRange(ValidateTimeout("Локальная модель", local.TimeoutSeconds));
        }

        if (request.Embeddings is { } embeddings)
        {
            if (embeddings.Enabled && string.IsNullOrWhiteSpace(embeddings.Model))
            {
                errors.Add("Эмбеддинги: укажите модель.");
            }

            if ((embeddings.Model ?? string.Empty).Trim().Length > MaxModelLength)
            {
                errors.Add($"Эмбеддинги: название модели длиннее {MaxModelLength} символов.");
            }

            errors.AddRange(ValidateUrl("Эмбеддинги", embeddings.BaseUrl, embeddings.Enabled));
            errors.AddRange(ValidateTimeout("Эмбеддинги", embeddings.TimeoutSeconds));

            if (embeddings.Dimensions is < 256 or > 2000)
            {
                errors.Add("Эмбеддинги: размерность должна быть от 256 до 2000.");
            }
        }

        if (request.Cloud is { } cloud)
        {
            if (cloud.Enabled && string.IsNullOrWhiteSpace(cloud.Model))
            {
                errors.Add("Облако: укажите модель.");
            }

            if ((cloud.Model ?? string.Empty).Trim().Length > MaxModelLength)
            {
                errors.Add($"Облако: название модели длиннее {MaxModelLength} символов.");
            }

            errors.AddRange(ValidateUrl("Облако", cloud.BaseUrl, cloud.Enabled));
            errors.AddRange(ValidateTimeout("Облако", cloud.TimeoutSeconds));

            if (cloud.ApiKey is { Length: > MaxApiKeyLength })
            {
                errors.Add($"Облако: API-ключ длиннее {MaxApiKeyLength} символов.");
            }
        }

        return errors;
    }

    private static IEnumerable<string> ValidateUrl(string title, string? value, bool enabled)
    {
        var trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            if (enabled)
            {
                yield return $"{title}: укажите адрес.";
            }

            yield break;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            yield return $"{title}: адрес должен начинаться с http:// или https://.";
        }
    }

    private static IEnumerable<string> ValidateTimeout(string title, int seconds)
    {
        if (seconds is < MinTimeoutSeconds or > MaxTimeoutSeconds)
        {
            yield return $"{title}: таймаут должен быть от {MinTimeoutSeconds} до {MaxTimeoutSeconds} секунд.";
        }
    }
}

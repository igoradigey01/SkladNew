using System.Text;
using System.Text.RegularExpressions;

namespace SkladApi.Services;

/// <summary>
/// Транслитерация и нормализация ЧПУ. Источник истины для slug — бэкенд,
/// клиент только предлагает значение.
/// </summary>
public static partial class SlugGenerator
{
    private static readonly Dictionary<char, string> Transliteration = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d",
        ['е'] = "e", ['ё'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n",
        ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t",
        ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch",
        ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "",
        ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
        ['і'] = "i", ['ї'] = "i", ['є'] = "e", ['ґ'] = "g",
    };

    public static string Generate(string? value, int maxLength = 120)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length * 2);

        foreach (var raw in value.Trim().ToLowerInvariant())
        {
            if (Transliteration.TryGetValue(raw, out var transliterated))
            {
                builder.Append(transliterated);
                continue;
            }

            if (raw is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(raw);
                continue;
            }

            if (raw is ' ' or '-' or '_' or '/' or '\\' or '.')
            {
                builder.Append('-');
            }
        }

        var slug = HyphenRuns().Replace(builder.ToString(), "-").Trim('-');

        if (slug.Length > maxLength)
        {
            slug = slug[..maxLength].Trim('-');
        }

        return slug;
    }

    [GeneratedRegex("-{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex HyphenRuns();
}

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SkladApi.Dtos;

namespace SkladApi.Services;

/// <summary>Общий разбор JSON-ответа модели в <see cref="ParsedDocumentDto"/>.</summary>
internal static class RecognitionDocumentParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new NullToZeroDoubleConverter() },
    };

    public static ParsedDocumentDto Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new JsonException("Модель вернула пустой ответ.");
        }

        var document = JsonSerializer.Deserialize<ParsedDocumentDto>(content, Options)
            ?? throw new JsonException("Модель вернула пустой документ.");

        document.Items ??= [];

        return document;
    }

    /// <summary>
    /// Модель вправе вернуть <c>null</c> вместо количества (текст без числа,
    /// «мдф шлифованный») — для нас это 0, а не ошибка десериализации.
    /// </summary>
    private sealed class NullToZeroDoubleConverter : JsonConverter<double>
    {
        public override double Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.Null => 0,
                JsonTokenType.String when double.TryParse(
                    reader.GetString(),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var parsed) => parsed,
                JsonTokenType.String => 0,
                _ => reader.GetDouble(),
            };

        public override void Write(
            Utf8JsonWriter writer,
            double value,
            JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }
}

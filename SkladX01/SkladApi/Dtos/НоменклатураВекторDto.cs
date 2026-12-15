using Pgvector;

namespace SkladApi.Dtos;

/// <summary>Строка номенклатуры вместе с сохранённым вектором эмбеддинга.</summary>
public class НоменклатураВекторDto
{
    public int Id { get; set; }
    public string Название { get; set; } = null!;
    public decimal? ЦенаПродажная { get; set; }
    public Vector? Вектор { get; set; }

    /// <summary>Косинусное сходство 0..1, заполняется нативным поиском &lt;=&gt;.</summary>
    public double? Cosine { get; set; }
}

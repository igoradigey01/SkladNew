namespace SkladApi.Dtos;

/// <summary>Тело POST /api/nomenclature/candidates/batch.</summary>
public sealed record CandidatesBatchRequest(
    IReadOnlyList<string>? Queries,
    int Limit = 5);

/// <summary>
/// Кандидат номенклатуры для ручного выбора позиции.
/// Форма ответа совпадает с GET /api/nomenclature/candidates.
/// </summary>
public sealed record НоменклатураКандидатDto(
    int Id,
    string Name,
    decimal? Price,
    double Score,
    double? Cosine,
    double Lexical);

/// <summary>Кандидаты по одной позиции документа.</summary>
public sealed record CandidatesBatchItem(
    string Query,
    IReadOnlyList<НоменклатураКандидатDto> Candidates);

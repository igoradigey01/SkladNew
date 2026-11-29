namespace SkladApi.Dtos;

/// <summary>Состояние сервиса эмбеддингов для админки.</summary>
public sealed record EmbeddingsStatusDto(
    bool Enabled,
    string BaseUrl,
    string Model,
    int Dimensions,
    bool NodeAvailable,
    int Total,
    int WithVector,
    int Stale);

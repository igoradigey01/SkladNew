namespace SkladApi.Services;

/// <summary>Зонд узла эмбеддингов: GET /api/tags.</summary>
public interface IEmbeddingsHealthProbe
{
    Task<bool> IsAliveAsync(CancellationToken cancellationToken);
}

using Microsoft.Extensions.DependencyInjection;

namespace SkladApi.Services;

/// <summary>
/// Фоновый backfill эмбеддингов: периодически считает векторы для позиций,
/// у которых он пуст или неверной длины (новые позиции, недоступная Ollama при создании).
/// </summary>
public sealed class EmbeddingBackfillService : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(5);
    private const int BatchSize = 16;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EmbeddingBackfillService> _logger;

    public EmbeddingBackfillService(
        IServiceScopeFactory scopeFactory,
        ILogger<EmbeddingBackfillService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);

        do
        {
            await BackfillAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task BackfillAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();

            var repository = scope.ServiceProvider
                .GetRequiredService<Repositories.IНоменклатураRepository>();
            var embeddings = scope.ServiceProvider.GetRequiredService<IEmbeddingService>();

            await repository.EnsureVectorColumnAsync();

            var pending = await repository.GetWithoutVectorAsync();

            // Никого нет — не дёргаем сеть/GPU в простое.
            if (pending.Count == 0)
            {
                return;
            }

            _logger.LogInformation(
                "Фоновый backfill эмбеддингов: позиций без вектора {Count}", pending.Count);

            foreach (var chunk in pending.Chunk(BatchSize))
            {
                var vectors = await embeddings.GetEmbeddingsAsync(
                    chunk.Select(item => item.Название).ToList(), cancellationToken);

                for (var index = 0; index < chunk.Length; index++)
                {
                    await repository.UpdateVectorAsync(
                        chunk[index].Id, VectorMath.ToBytes(vectors[index]));
                }
            }

            _logger.LogInformation(
                "Фоновый backfill эмбеддингов: обновлено {Count}", pending.Count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Остановка приложения.
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Фоновый backfill эмбеддингов не выполнен");
        }
    }
}

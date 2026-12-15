using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pgvector;

namespace SkladApi.Services;

/// <summary>
/// Фоновый backfill эмбеддингов: периодически считает векторы для позиций,
/// у которых он пуст или неверной длины (новые позиции, недоступная Ollama при создании).
/// </summary>
public sealed class EmbeddingBackfillService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly EmbeddingBackfillSettings _settings;
    private readonly IOptionsMonitor<EmbeddingSettings> _embeddings;
    private readonly ILogger<EmbeddingBackfillService> _logger;

    public EmbeddingBackfillService(
        IServiceScopeFactory scopeFactory,
        IOptions<EmbeddingBackfillSettings> settings,
        IOptionsMonitor<EmbeddingSettings> embeddings,
        ILogger<EmbeddingBackfillService> logger)
    {
        _scopeFactory = scopeFactory;
        _settings = settings.Value;
        _embeddings = embeddings;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = Math.Max(1, _settings.IntervalMinutes);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));

        do
        {
            await BackfillAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task BackfillAsync(CancellationToken cancellationToken)
    {
        // Сервис эмбеддингов выключен в админке — не ходим ни в БД, ни в сеть.
        if (!_embeddings.CurrentValue.IsConfigured)
        {
            return;
        }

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

            foreach (var chunk in pending.Chunk(Math.Clamp(_settings.BatchSize, 1, 64)))
            {
                var vectors = await embeddings.GetEmbeddingsAsync(
                    chunk.Select(item => item.Название).ToList(), cancellationToken);

                for (var index = 0; index < chunk.Length; index++)
                {
                    await repository.UpdateVectorAsync(
                        chunk[index].Id, new Vector(vectors[index]));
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

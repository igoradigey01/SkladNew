using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Pgvector;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class NomenclatureEmbeddingSyncTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    [Fact]
    public async Task Candidates_falls_back_to_lexical_when_embedding_fails()
    {
        var embeddings = new FakeEmbeddingService
        {
            OnEmbedding = _ => throw new HttpRequestException("Ollama недоступна"),
        };
        var repository = new FakeNomenclatureRepository
        {
            WithVector = [],
            QuickRows =
            [
                new НоменклатураQuickDto
                {
                    Id = 1,
                    Код = "НМ-00001",
                    Название = "Плёнка стрейч 500мм",
                    ЕдИзм = "рул",
                    ЦенаПродажная = 100,
                },
            ],
        };
        var controller = Create(repository, embeddings);

        var result = await controller.Candidates("плёнка стрейч", 5, default);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = JsonSerializer.Serialize(ok.Value, Json);
        Assert.Contains("\"Id\":1", json);
        Assert.Contains("Плёнка стрейч 500мм", json);
    }

    [Fact]
    public async Task Candidates_falls_back_to_lexical_when_no_vectors()
    {
        var embeddings = new FakeEmbeddingService();
        var repository = new FakeNomenclatureRepository
        {
            WithVector = [],
            QuickRows =
            [
                new НоменклатураQuickDto
                {
                    Id = 7,
                    Код = "НМ-00007",
                    Название = "Плёнка стрейч 500мм",
                    ЕдИзм = "рул",
                    ЦенаПродажная = 100,
                },
            ],
        };
        var controller = Create(repository, embeddings);

        var result = await controller.Candidates("плёнка", 5, default);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Contains("\"Id\":7", JsonSerializer.Serialize(ok.Value, Json));
    }

    [Fact]
    public async Task Search_falls_back_to_lexical_when_vector_search_is_disabled()
    {
        var embeddings = new FakeEmbeddingService
        {
            IsAvailable = false,
            OnEmbedding = _ => throw new InvalidOperationException("сеть запрещена"),
        };
        var repository = new FakeNomenclatureRepository
        {
            QuickRows =
            [
                new НоменклатураQuickDto
                {
                    Id = 11,
                    Код = "НМ-00011",
                    Название = "Плёнка стрейч 500мм",
                    ЕдИзм = "рул",
                    ЦенаПродажная = 100,
                },
            ],
        };
        var controller = Create(repository, embeddings);

        var result = await controller.Search("плёнка стрейч", 5, default);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = JsonSerializer.Serialize(ok.Value, Json);
        Assert.Contains("\"Id\":11", json);
        Assert.Contains("Плёнка стрейч 500мм", json);
    }

    [Fact]
    public async Task Create_writes_vector_for_new_item()
    {
        var embeddings = new FakeEmbeddingService();
        var repository = new FakeNomenclatureRepository { CreatedId = 42 };
        var controller = Create(repository, embeddings);

        var result = await controller.Create(ValidRequest());

        Assert.IsType<CreatedResult>(result);

        var updated = Assert.Single(repository.Updated);
        Assert.Equal(42, updated.Id);
        Assert.Equal(768, updated.Vector.ToArray().Length);
    }

    [Fact]
    public async Task Create_survives_embedding_failure()
    {
        var embeddings = new FakeEmbeddingService
        {
            OnEmbedding = _ => throw new HttpRequestException("Ollama недоступна"),
        };
        var repository = new FakeNomenclatureRepository { CreatedId = 43 };
        var controller = Create(repository, embeddings);

        var result = await controller.Create(ValidRequest());

        Assert.IsType<CreatedResult>(result);
        Assert.Empty(repository.Updated);
    }

    private static NomenclatureController Create(
        IНоменклатураRepository repository,
        IEmbeddingService embeddings) =>
        new(repository, embeddings, NullLogger<NomenclatureController>.Instance);

    private static СоздатьНоменклатуруRequest ValidRequest() =>
        new()
        {
            Код = "НМ-90001",
            Название = "Плёнка стрейч 500мм",
            БазоваяЕдИзмId = 1,
            ТипId = 1,
        };

    private sealed class FakeEmbeddingService : IEmbeddingService
    {
        public bool IsAvailable { get; init; } = true;

        public int Dimensions => 768;

        public Func<string, float[]>? OnEmbedding { get; set; }

        public Task<float[]> GetEmbeddingAsync(
            string text,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OnEmbedding is null ? Vector() : OnEmbedding(text));

        public Task<float[][]> GetEmbeddingsAsync(
            IReadOnlyList<string> texts,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(texts.Select(_ => Vector()).ToArray());

        private static float[] Vector() => Enumerable.Repeat(0.1f, 768).ToArray();
    }

    private sealed class FakeNomenclatureRepository : IНоменклатураRepository
    {
        public IReadOnlyList<НоменклатураВекторDto> WithVector { get; init; } = [];
        public IReadOnlyList<НоменклатураQuickDto> QuickRows { get; init; } = [];
        public int CreatedId { get; init; } = 1;
        public List<(int Id, Vector Vector)> Updated { get; } = [];

        public Task<IReadOnlyList<НоменклатураВекторDto>> GetWithVectorAsync() =>
            Task.FromResult(WithVector);

        public Task<IReadOnlyList<НоменклатураВекторDto>> SearchByVectorAsync(
            Vector query, int limit)
        {
            var q = query.ToArray();
            var rows = WithVector
                .Select(row => new НоменклатураВекторDto
                {
                    Id = row.Id,
                    Название = row.Название,
                    ЦенаПродажная = row.ЦенаПродажная,
                    Вектор = row.Вектор,
                    Cosine = row.Вектор is null
                        ? 0
                        : VectorMath.Cosine(q, VectorMath.ToFloats(row.Вектор)),
                })
                .OrderByDescending(row => row.Cosine)
                .Take(limit)
                .ToList();

            return Task.FromResult<IReadOnlyList<НоменклатураВекторDto>>(rows);
        }

        public Task<(int Total, int WithVector)> GetVectorStatsAsync() =>
            Task.FromResult((0, 0));

        public Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAsync(
            string query, int limit) => Task.FromResult(QuickRows);

        public Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAnyAsync(
            IReadOnlyList<string> terms, int limit) => Task.FromResult(QuickRows);

        public Task<int> CreateAsync(СоздатьНоменклатуруRequest request) =>
            Task.FromResult(CreatedId);

        public Task UpdateVectorAsync(int id, Vector vector)
        {
            Updated.Add((id, vector));

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<НоменклатураDto>> GetActiveAsync() =>
            Task.FromResult<IReadOnlyList<НоменклатураDto>>([]);

        public Task EnsureVectorColumnAsync() => Task.CompletedTask;

        public Task<IReadOnlyList<НоменклатураВекторDto>> GetWithoutVectorAsync() =>
            Task.FromResult<IReadOnlyList<НоменклатураВекторDto>>([]);

        public Task<string> GetNextCodeAsync() => Task.FromResult("НМ-00001");

        public Task<НоменклатураReferencesDto> GetReferencesAsync() =>
            Task.FromResult(new НоменклатураReferencesDto());

        public Task<IReadOnlyList<ХарактеристикаВидаDto>> GetCharacteristicsAsync(int видId) =>
            Task.FromResult<IReadOnlyList<ХарактеристикаВидаDto>>([]);
    }
}

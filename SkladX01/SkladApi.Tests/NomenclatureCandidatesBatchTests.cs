using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Pgvector;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class NomenclatureCandidatesBatchTests
{
    private static readonly НоменклатураВекторDto Шайба = new()
    {
        Id = 1,
        Название = "Шайба Цинк_10",
        ЦенаПродажная = 280,
        Вектор = new Vector(new float[] { 1f, 0f, 0f }),
    };

    private static readonly НоменклатураВекторDto Гайка = new()
    {
        Id = 2,
        Название = "Гайка Цинк_10",
        ЦенаПродажная = 250,
        Вектор = new Vector(new float[] { 0f, 1f, 0f }),
    };

    [Fact]
    public async Task Batch_uses_one_embedding_call_and_keeps_query_order()
    {
        var embeddings = new CountingEmbeddingService(vectorFor: text =>
            text.StartsWith("Шайба", StringComparison.OrdinalIgnoreCase)
                ? [1f, 0f, 0f]
                : [0f, 1f, 0f]);
        var controller = Create(embeddings);

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["Шайба цинк 10", "Гайка цинк 10"], 5), default);

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(ok.Value);

        Assert.Equal(1, embeddings.BatchCalls);
        Assert.Equal(2, items.Count);
        Assert.Equal("Шайба цинк 10", items[0].Query);
        Assert.Equal("Гайка цинк 10", items[1].Query);
        Assert.Equal(1, items[0].Candidates[0].Id);
        Assert.Equal(2, items[1].Candidates[0].Id);
    }

    [Fact]
    public async Task Batch_respects_limit()
    {
        var controller = Create(new CountingEmbeddingService(_ => [1f, 0f, 0f]));

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["шайба", "гайка"], 1), default);

        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.All(items, item => Assert.Single(item.Candidates));
    }

    [Fact]
    public async Task Batch_skips_blank_queries()
    {
        var embeddings = new CountingEmbeddingService(_ => [1f, 0f, 0f]);
        var controller = Create(embeddings);

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["  ", "шайба", ""], 5), default);

        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Single(items);
        Assert.Equal("шайба", items[0].Query);
    }

    [Fact]
    public async Task Batch_rejects_empty_list()
    {
        var controller = Create(new CountingEmbeddingService(_ => [1f, 0f, 0f]));

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest([], 5), default);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Batch_rejects_too_many_queries()
    {
        var controller = Create(new CountingEmbeddingService(_ => [1f, 0f, 0f]));
        var queries = Enumerable.Range(1, 101).Select(i => $"позиция {i}").ToList();

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(queries, 5), default);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Batch_falls_back_to_lexical_when_embedding_fails()
    {
        var embeddings = new CountingEmbeddingService(_ => [1f, 0f, 0f])
        {
            ThrowOnBatch = true,
        };
        var controller = Create(embeddings, quickRows: [Quick(7, "Плёнка стрейч 500мм")]);

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["плёнка стрейч"], 5), default);

        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Single(items);
        Assert.Equal(7, items[0].Candidates[0].Id);
        Assert.Null(items[0].Candidates[0].Cosine);
    }

    [Fact]
    public async Task Batch_goes_lexical_without_touching_network_when_disabled()
    {
        var embeddings = new CountingEmbeddingService(_ => [1f, 0f, 0f])
        {
            IsAvailable = false,
        };
        var controller = Create(embeddings, quickRows: [Quick(9, "Гайка Цинк_10")]);

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["гайка"], 5), default);

        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Equal(0, embeddings.BatchCalls);
        Assert.Equal(9, items[0].Candidates[0].Id);
    }

    [Fact]
    public async Task Lexical_fallback_searches_by_words_when_phrase_not_found()
    {
        var embeddings = new CountingEmbeddingService(_ => [1f, 0f, 0f])
        {
            IsAvailable = false,
        };
        var repository = new FakeNomenclatureRepository
        {
            AnyRows = [Quick(5, "Шайба Цинк_10")],
        };
        var controller = Create(embeddings, repository: repository);

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["Шайба цинк 10 ГОСТ 11371-78"], 5), default);

        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Equal(5, Assert.Single(items[0].Candidates).Id);
        Assert.Equal(
            new[] { "шайб", "цинк", "10", "гост", "11371", "78" },
            repository.AnyTerms);
    }

    [Fact]
    public async Task Lexical_fallback_keeps_candidates_with_same_numbers()
    {
        var embeddings = new CountingEmbeddingService(_ => [1f, 0f, 0f])
        {
            IsAvailable = false,
        };
        var repository = new FakeNomenclatureRepository
        {
            AnyRows = [Quick(1, "Гвозди 40"), Quick(2, "Гвозди 2,5 х 50")],
        };
        var controller = Create(embeddings, repository: repository);

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["гвозди 2,5х50"], 5), default);

        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Equal(2, Assert.Single(items[0].Candidates).Id);
    }

    [Fact]
    public async Task Lexical_fallback_returns_empty_without_matches()
    {
        var embeddings = new CountingEmbeddingService(_ => [1f, 0f, 0f])
        {
            IsAvailable = false,
        };
        var controller = Create(embeddings);

        var result = await controller.CandidatesBatch(
            new CandidatesBatchRequest(["уголок перфорированный"], 5), default);

        var items = Assert.IsAssignableFrom<IReadOnlyList<CandidatesBatchItem>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Empty(items[0].Candidates);
    }

    [Fact]
    public async Task Single_candidates_response_keeps_same_shape()
    {
        var controller = Create(new CountingEmbeddingService(_ => [1f, 0f, 0f]));

        var result = await controller.Candidates("шайба цинк 10", 5, default);

        var candidates = Assert.IsAssignableFrom<IReadOnlyList<НоменклатураКандидатDto>>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Equal(1, candidates[0].Id);
        Assert.Equal("Шайба Цинк_10", candidates[0].Name);
        Assert.True(candidates[0].Cosine > 0.9);
    }

    private static NomenclatureController Create(
        IEmbeddingService embeddings,
        IReadOnlyList<НоменклатураQuickDto>? quickRows = null,
        FakeNomenclatureRepository? repository = null) =>
        new(
            repository ?? new FakeNomenclatureRepository
            {
                WithVector = [Шайба, Гайка],
                QuickRows = quickRows ?? [],
            },
            embeddings,
            NullLogger<NomenclatureController>.Instance);

    private static НоменклатураQuickDto Quick(int id, string name) => new()
    {
        Id = id,
        Код = $"НМ-{id:00000}",
        Название = name,
        ЕдИзм = "шт",
        ЦенаПродажная = 100,
    };

    private sealed class CountingEmbeddingService(Func<string, float[]> vectorFor)
        : IEmbeddingService
    {
        public bool IsAvailable { get; init; } = true;

        public int Dimensions => 3;

        public bool ThrowOnBatch { get; init; }

        public int BatchCalls { get; private set; }

        public Task<float[]> GetEmbeddingAsync(
            string text,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(vectorFor(text));

        public Task<float[][]> GetEmbeddingsAsync(
            IReadOnlyList<string> texts,
            CancellationToken cancellationToken = default)
        {
            BatchCalls++;

            if (ThrowOnBatch)
            {
                throw new HttpRequestException("Ollama недоступна");
            }

            return Task.FromResult(texts.Select(vectorFor).ToArray());
        }
    }

    private sealed class FakeNomenclatureRepository : IНоменклатураRepository
    {
        public IReadOnlyList<НоменклатураВекторDto> WithVector { get; init; } = [];
        public IReadOnlyList<НоменклатураQuickDto> QuickRows { get; init; } = [];
        public IReadOnlyList<НоменклатураQuickDto> AnyRows { get; init; } = [];
        public IReadOnlyList<string>? AnyTerms { get; private set; }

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
            Task.FromResult((WithVector.Count, WithVector.Count));

        public Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAsync(
            string query, int limit) => Task.FromResult(QuickRows);

        public Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAnyAsync(
            IReadOnlyList<string> terms, int limit)
        {
            AnyTerms = terms;

            return Task.FromResult(AnyRows);
        }

        public Task<IReadOnlyList<НоменклатураDto>> GetActiveAsync() =>
            Task.FromResult<IReadOnlyList<НоменклатураDto>>([]);

        public Task EnsureVectorColumnAsync() => Task.CompletedTask;

        public Task<IReadOnlyList<НоменклатураВекторDto>> GetWithoutVectorAsync() =>
            Task.FromResult<IReadOnlyList<НоменклатураВекторDto>>([]);

        public Task UpdateVectorAsync(int id, Vector vector) => Task.CompletedTask;

        public Task<int> CreateAsync(СоздатьНоменклатуруRequest request) => Task.FromResult(1);

        public Task<string> GetNextCodeAsync() => Task.FromResult("НМ-00001");

        public Task<НоменклатураReferencesDto> GetReferencesAsync() =>
            Task.FromResult(new НоменклатураReferencesDto());

        public Task<IReadOnlyList<ХарактеристикаВидаDto>> GetCharacteristicsAsync(int видId) =>
            Task.FromResult<IReadOnlyList<ХарактеристикаВидаDto>>([]);
    }
}

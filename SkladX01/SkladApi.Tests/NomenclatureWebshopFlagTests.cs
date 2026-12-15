using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Pgvector;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

public class NomenclatureWebshopFlagTests
{
    [Fact]
    public async Task Get_onlyWebshop_returns_only_flagged_items()
    {
        var controller = CreateController(
        [
            new НоменклатураDto
            {
                Id = 1,
                Название = "Шкаф",
                ПоказыватьВМагазине = true,
            },
            new НоменклатураDto
            {
                Id = 2,
                Название = "Петля",
                ПоказыватьВМагазине = false,
            },
        ]);

        var result = await controller.Get(null, onlyWebshop: true, limit: 50);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IReadOnlyList<НоменклатураDto>>(ok.Value);
        var item = Assert.Single(items);
        Assert.Equal(1, item.Id);
    }

    [Fact]
    public async Task Get_without_onlyWebshop_returns_all_active_items()
    {
        var controller = CreateController(
        [
            new НоменклатураDto { Id = 1, ПоказыватьВМагазине = true },
            new НоменклатураDto { Id = 2, ПоказыватьВМагазине = false },
        ]);

        var result = await controller.Get(null, onlyWebshop: false, limit: 50);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IReadOnlyList<НоменклатураDto>>(ok.Value);
        Assert.Equal(2, items.Count);
    }

    [Theory]
    [InlineData(null, 1, true)]   // не задан, товар → на витрину
    [InlineData(null, 2, false)]  // не задан, услуга → нет
    [InlineData(null, 3, false)]  // не задан, материал → нет
    [InlineData(false, 1, false)] // явно скрыт, даже если товар
    [InlineData(true, 3, true)]   // явно показан материал
    public void ResolveWebshopVisibility_flag_wins_over_type(
        bool? explicitFlag,
        int типId,
        bool expected)
    {
        Assert.Equal(
            expected,
            НоменклатураRepository.ResolveWebshopVisibility(explicitFlag, типId));
    }

    private static NomenclatureController CreateController(
        IReadOnlyList<НоменклатураDto> items) =>
        new(
            new FakeRepository(items),
            new StubEmbeddingService(),
            NullLogger<NomenclatureController>.Instance);

    private sealed class FakeRepository(IReadOnlyList<НоменклатураDto> items)
        : IНоменклатураRepository
    {
        public Task<IReadOnlyList<НоменклатураDto>> GetActiveAsync() =>
            Task.FromResult(items);

        public Task EnsureVectorColumnAsync() => Task.CompletedTask;

        public Task<IReadOnlyList<НоменклатураВекторDto>> GetWithoutVectorAsync() =>
            Task.FromResult<IReadOnlyList<НоменклатураВекторDto>>([]);

        public Task<IReadOnlyList<НоменклатураВекторDto>> GetWithVectorAsync() =>
            Task.FromResult<IReadOnlyList<НоменклатураВекторDto>>([]);

        public Task<IReadOnlyList<НоменклатураВекторDto>> SearchByVectorAsync(
            Vector query, int limit) =>
            Task.FromResult<IReadOnlyList<НоменклатураВекторDto>>([]);

        public Task<(int Total, int WithVector)> GetVectorStatsAsync() =>
            Task.FromResult((0, 0));

        public Task UpdateVectorAsync(int id, Vector vector) => Task.CompletedTask;

        public Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAsync(
            string query, int limit) =>
            Task.FromResult<IReadOnlyList<НоменклатураQuickDto>>([]);

        public Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAnyAsync(
            IReadOnlyList<string> terms, int limit) =>
            Task.FromResult<IReadOnlyList<НоменклатураQuickDto>>([]);

        public Task<string> GetNextCodeAsync() => Task.FromResult("НМ-00001");

        public Task<НоменклатураReferencesDto> GetReferencesAsync() =>
            Task.FromResult(new НоменклатураReferencesDto());

        public Task<IReadOnlyList<ХарактеристикаВидаDto>> GetCharacteristicsAsync(
            int видId) =>
            Task.FromResult<IReadOnlyList<ХарактеристикаВидаDto>>([]);

        public Task<int> CreateAsync(СоздатьНоменклатуруRequest request) =>
            Task.FromResult(0);
    }
}

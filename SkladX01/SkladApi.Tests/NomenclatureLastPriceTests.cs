using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Repositories;
using Xunit;

namespace SkladApi.Tests;

public class NomenclatureLastPriceTests
{
    [Fact]
    public async Task Returns_price_from_receipt_and_passes_supplier()
    {
        var repository = new FakePurchasePriceRepository
        {
            Result = new LastPurchasePriceDto
            {
                Price = 3050m,
                Date = new DateTime(2026, 11, 22),
                ReceiptNumber = "П-ABC123",
                SupplierId = 6,
                SupplierName = "ООО «Вектор»",
                Source = "receipt",
            },
        };
        var controller = Create();

        var result = await controller.LastPrice(1208, 6, repository, default);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var price = Assert.IsType<LastPurchasePriceDto>(ok.Value);
        Assert.Equal(3050m, price.Price);
        Assert.Equal("П-ABC123", price.ReceiptNumber);
        Assert.Equal(6, price.SupplierId);
        Assert.Equal("receipt", price.Source);
        Assert.Equal(6, repository.LastSupplierId);
    }

    [Fact]
    public async Task Returns_card_price_when_there_are_no_receipts()
    {
        var repository = new FakePurchasePriceRepository
        {
            Result = new LastPurchasePriceDto { Price = 450m, Source = "card" },
        };
        var controller = Create();

        var result = await controller.LastPrice(5, null, repository, default);

        var price = Assert.IsType<LastPurchasePriceDto>(
            Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(450m, price.Price);
        Assert.Equal("card", price.Source);
        Assert.Null(repository.LastSupplierId);
    }

    [Fact]
    public async Task Returns_404_for_unknown_nomenclature()
    {
        var controller = Create();

        var result = await controller.LastPrice(
            999, null, new FakePurchasePriceRepository(), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    private static NomenclatureController Create() =>
        new(null!, null!, NullLogger<NomenclatureController>.Instance);

    private sealed class FakePurchasePriceRepository : IPurchasePriceRepository
    {
        public LastPurchasePriceDto? Result { get; init; }
        public int? LastSupplierId { get; private set; }

        public Task<LastPurchasePriceDto?> GetLastAsync(
            int nomenclatureId,
            int? supplierId,
            CancellationToken cancellationToken = default)
        {
            LastSupplierId = supplierId;

            return Task.FromResult(Result);
        }
    }
}

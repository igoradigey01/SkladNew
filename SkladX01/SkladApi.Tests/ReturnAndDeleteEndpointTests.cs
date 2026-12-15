using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SkladApi.Controllers;
using SkladApi.Dtos;
using SkladApi.Repositories;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Models;
using SkladDB.Services;
using Xunit;

namespace SkladApi.Tests;

/// <summary>
/// Возвраты (товар/деньги) и удаление ошибочных документов сделки.
/// </summary>
public class ReturnAndDeleteEndpointTests
{
    private static readonly Guid DealId =
        Guid.Parse("D0000000-0000-0000-0000-000000000777");

    [Fact]
    public async Task CreatePayment_passes_return_flag_to_repository()
    {
        var payment = new ПринятыеДеньгиDto
        {
            Id = 900,
            Дата = new DateTime(2026, 11, 26),
            Сумма = 3000m,
            СделкаId = DealId,
            СпособОплаты = 1,
            ОперацияТип = 2,
        };

        var payments = new StubPaymentRepository(
            new СозданиеПлатежаРезультат(СозданиеПлатежаСтатус.Успех, payment));

        var (controller, _, _) = Create(payments: payments);

        var dto = new СоздатьПлатежDto
        {
            Дата = new DateTime(2026, 11, 26),
            Сумма = 3000m,
            СпособОплаты = 1,
            Возврат = true,
        };

        var result = await controller.CreatePayment(DealId, dto, CancellationToken.None);

        var created = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(201, created.StatusCode);
        Assert.True(payments.LastDto?.Возврат);
        Assert.Equal(2, payment.ОперацияТип);
    }

    [Fact]
    public async Task CreateInvoice_passes_return_flag_to_repository()
    {
        var invoice = new ОтпущенныйТоварDto
        {
            Id = 901,
            Номер = "В-ABC123",
            Дата = new DateTime(2026, 11, 26),
            Сумма = -7800m,
            СделкаId = DealId,
        };

        var invoices = new StubInvoiceRepository(
            new СозданиеНакладнойРезультат(СозданиеНакладнойСтатус.Успех, invoice));

        var (controller, _, _) = Create(invoices: invoices);

        var dto = new СоздатьНакладнуюDto
        {
            Дата = new DateTime(2026, 11, 26),
            Возврат = true,
            Строки =
            [
                new СоздатьСтрокуНакладнойDto
                {
                    НоменклатураId = 10,
                    Количество = 2m,
                    Цена = 3900m,
                },
            ],
        };

        var result = await controller.CreateInvoice(DealId, dto, CancellationToken.None);

        var created = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(201, created.StatusCode);
        Assert.True(invoices.LastВозврат);
    }

    [Fact]
    public async Task DeleteInvoice_returns_not_found_for_foreign_invoice()
    {
        var invoices = new StubInvoiceRepository(
            new СозданиеНакладнойРезультат(СозданиеНакладнойСтатус.Успех))
        {
            BelongsToDeal = false,
        };

        var (controller, _, _) = Create(invoices: invoices);

        var result = await controller.DeleteInvoice(DealId, 123, CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task DeleteInvoice_removes_entity_and_writes_delete_audit()
    {
        var invoices = new StubInvoiceRepository(
            new СозданиеНакладнойРезультат(СозданиеНакладнойСтатус.Успех))
        {
            BelongsToDeal = true,
            Rows =
            [
                new СтрокаНакладнойDto
                {
                    Id = 5,
                    НоменклатураId = 10,
                    Номенклатура = "Товар",
                    Количество = 2m,
                    Цена = 3900m,
                    Сумма = 7800m,
                },
            ],
        };

        var audit = new RecordingAuditService();
        var (controller, context, _) = Create(invoices: invoices, audit: audit);

        context.НакладныеРасходы.Add(new НакладнаяРасход
        {
            Id = 123,
            UETR = Guid.NewGuid(),
            Номер = "О-OLD001",
            Дата = new DateTime(2026, 11, 20),
            КлиентId = 1,
            КодСделки = DealId,
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var result = await controller.DeleteInvoice(DealId, 123, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.False(await context.НакладныеРасходы.AnyAsync(i => i.Id == 123));
        Assert.Equal(AuditEntityTypes.Invoice, audit.LastEntityType);
        Assert.Equal(AuditActions.Delete, audit.LastAction);
    }

    [Fact]
    public async Task DeletePayment_returns_not_found_for_unknown_payment()
    {
        var payments = new StubPaymentRepository(
            new СозданиеПлатежаРезультат(СозданиеПлатежаСтатус.Успех))
        {
            Existing = null,
        };

        var (controller, _, _) = Create(payments: payments);

        var result = await controller.DeletePayment(DealId, 404, CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task DeletePayment_removes_entity_and_writes_delete_audit()
    {
        var payments = new StubPaymentRepository(
            new СозданиеПлатежаРезультат(СозданиеПлатежаСтатус.Успех))
        {
            Existing = new ПринятыеДеньгиDto
            {
                Id = 321,
                Дата = new DateTime(2026, 11, 20),
                Сумма = 5000m,
                СделкаId = DealId,
                СпособОплаты = 1,
                ОперацияТип = 1,
            },
        };

        var audit = new RecordingAuditService();
        var (controller, context, _) = Create(payments: payments, audit: audit);

        context.Деньги.Add(new Деньги
        {
            Id = 321,
            UETR = Guid.NewGuid(),
            Date = new DateTime(2026, 11, 20),
            OperationType = 1,
            CounterpartyId = 1,
            CounterpartyType = 1,
            КодСделки = DealId,
            Sum = 5000m,
            PaymentMethod = 1,
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var result = await controller.DeletePayment(DealId, 321, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.False(await context.Деньги.AnyAsync(m => m.Id == 321));
        Assert.Equal(AuditEntityTypes.Payment, audit.LastEntityType);
        Assert.Equal(AuditActions.Delete, audit.LastAction);
    }

    private static (КлиентController Controller, SkladContext Context, RecordingAuditService Audit)
        Create(
            StubInvoiceRepository? invoices = null,
            StubPaymentRepository? payments = null,
            RecordingAuditService? audit = null)
    {
        var options = new DbContextOptionsBuilder<SkladContext>()
            .UseInMemoryDatabase($"returns-deletes-{Guid.NewGuid()}")
            .Options;

        var context = new SkladContext(options, new FakeCurrentUserService());
        audit ??= new RecordingAuditService();

        var controller = new КлиентController(
            new FakeКлиентRepository(),
            new FakeМеткаРасчетRepository(),
            invoices ?? new StubInvoiceRepository(
                new СозданиеНакладнойРезультат(СозданиеНакладнойСтатус.Успех)),
            payments ?? new StubPaymentRepository(
                new СозданиеПлатежаРезультат(СозданиеПлатежаСтатус.Успех)),
            new FakeVoiceSearch(),
            audit,
            context,
            NullLogger<КлиентController>.Instance);

        return (controller, context, audit);
    }

    private sealed class StubInvoiceRepository(СозданиеНакладнойРезультат result)
        : IОтпущенныйТоварRepository
    {
        public bool BelongsToDeal { get; init; } = true;
        public IReadOnlyList<СтрокаНакладнойDto> Rows { get; init; } = [];
        public bool? LastВозврат { get; private set; }

        public Task<СозданиеНакладнойРезультат> CreateAsync(
            Guid dealId,
            DateTime? date,
            string? comment,
            IReadOnlyList<СоздатьСтрокуНакладнойDto> rows,
            bool возврат,
            CancellationToken cancellationToken = default)
        {
            LastВозврат = возврат;

            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<ОтпущенныйТоварDto>> GetByDealIdAsync(Guid dealId) =>
            Task.FromResult<IReadOnlyList<ОтпущенныйТоварDto>>([]);

        public Task<bool> InvoiceBelongsToDealAsync(
            Guid dealId,
            int invoiceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(BelongsToDeal);

        public Task<IReadOnlyList<СтрокаНакладнойDto>> GetRowsAsync(
            int invoiceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Rows);
    }

    private sealed class StubPaymentRepository(СозданиеПлатежаРезультат result)
        : IПринятыеДеньгиRepository
    {
        public ПринятыеДеньгиDto? Existing { get; init; }
        public СоздатьПлатежDto? LastDto { get; private set; }

        public Task<IReadOnlyList<ПринятыеДеньгиDto>> GetByDealIdAsync(Guid dealId) =>
            Task.FromResult<IReadOnlyList<ПринятыеДеньгиDto>>([]);

        public Task<ПринятыеДеньгиDto?> GetByIdAsync(
            Guid dealId,
            int paymentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Existing);

        public Task<СозданиеПлатежаРезультат> CreateAsync(
            Guid dealId,
            СоздатьПлатежDto dto,
            CancellationToken cancellationToken = default)
        {
            LastDto = dto;

            return Task.FromResult(result);
        }
    }

    private sealed class RecordingAuditService : IAuditService
    {
        public string? LastEntityType { get; private set; }
        public string? LastAction { get; private set; }

        public Task LogChangeAsync(
            string entityType,
            long entityId,
            string action,
            object? oldValue,
            object? newValue,
            CancellationToken cancellationToken = default)
        {
            LastEntityType = entityType;
            LastAction = action;

            return Task.CompletedTask;
        }
    }

    private sealed class FakeCurrentUserService : ICurrentUserService
    {
        public string? UserId => null;
    }

    private sealed class FakeКлиентRepository : IКлиентRepository
    {
        public Task<IReadOnlyList<КлиентDto>> GetAllAsync(
            string? phone,
            string? alias,
            string? city,
            string? query,
            string sort,
            bool descending,
            bool activeOnly) =>
            Task.FromResult<IReadOnlyList<КлиентDto>>([]);

        public Task<КлиентDto?> GetByIdAsync(int id) =>
            Task.FromResult<КлиентDto?>(null);

        public Task<КлиентSummaryDto?> GetSummaryAsync(int clientId) =>
            Task.FromResult<КлиентSummaryDto?>(null);
    }

    private sealed class FakeМеткаРасчетRepository : IMеткаРасчетRepository
    {
        public Task<IReadOnlyList<МеткаРасчетDto>> GetByClientIdAsync(int clientId) =>
            Task.FromResult<IReadOnlyList<МеткаРасчетDto>>([]);

        public Task<МеткаРасчетDto> CreateAsync(
            int clientId,
            DateTime? date,
            string? comment,
            string? number = null) =>
            Task.FromResult(new МеткаРасчетDto());
    }

    private sealed class FakeVoiceSearch : IClientVoiceSearchService
    {
        public Task<IReadOnlyList<ClientCandidate>> SearchAsync(
            string text,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClientCandidate>>([]);
    }
}

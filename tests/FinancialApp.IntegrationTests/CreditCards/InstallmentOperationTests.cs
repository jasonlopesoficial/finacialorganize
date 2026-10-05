using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.CreditCards;

/// <summary>FIN-043: antecipar parcelas com desconto e estornar a compra; isolamento.</summary>
public sealed class InstallmentOperationTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 22, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;
    private Guid _card;
    private Guid _electronics;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família");
        await using var owner = As();
        await owner.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _card = (await owner.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa", CardBrand.Visa, 10_000m, 3, 10))).Value;
        await using var read = db.CreateContext(_family.Id);
        _electronics = await read.Set<Category>().Where(c => c.SystemKey == "expense.compras").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin043_anticipating_two_of_eight_with_30_discount_puts_1170_on_the_current_invoice()
    {
        var plan = await PurchaseAsync("Notebook", 6000m, 10);
        await AdvanceUntilFutureCountAsync(plan, 8);

        await using var owner = As();
        var before = (await QueryAsync(owner, new GetInstallmentPlanQuery(plan))).Value;
        var currentBefore = before.Lines.Count(l => l.Stage == InstallmentStage.Current);

        (await owner.HandleAsync<AnticipateInstallmentsCommand, Result>(new AnticipateInstallmentsCommand(plan, 9))).Error.ShouldBe(CreditCardErrors.NothingToAnticipate);
        (await owner.HandleAsync<AnticipateInstallmentsCommand, Result>(new AnticipateInstallmentsCommand(plan, 2, 1200m))).Error.ShouldBe(CreditCardErrors.InvalidDiscount);
        (await owner.HandleAsync<AnticipateInstallmentsCommand, Result>(new AnticipateInstallmentsCommand(plan, 2, 30m))).IsSuccess.ShouldBeTrue();

        var after = (await QueryAsync(owner, new GetInstallmentPlanQuery(plan))).Value;
        after.FutureCount.ShouldBe(6);
        after.Lines.Count(l => l.Stage == InstallmentStage.Current).ShouldBe(currentBefore + 2);
        after.Lines.Where(l => l.Stage == InstallmentStage.Current).Select(l => l.Number).ShouldContain(10, "antecipa as últimas");

        await using var read = db.CreateContext(_family.Id);
        var currentInvoice = await read.Set<Transaction>().Where(t => t.Type == TransactionType.Refund && t.Description == "Desconto na antecipação: Notebook")
            .Select(t => t.CreditCardInvoiceId).SingleAsync(TestContext.Current.CancellationToken);
        var net = await read.Set<Transaction>().Where(t => t.CreditCardInvoiceId == currentInvoice && t.Status != TransactionStatus.Canceled)
            .SumAsync(t => t.Type == TransactionType.Refund ? -t.Amount.Amount : t.Amount.Amount, TestContext.Current.CancellationToken);
        net.ShouldBe((currentBefore * 600m) + 1170m, "parcelas que já estavam + 2 × 600 − 30");
    }

    [Fact]
    public async Task Refund_cancels_future_installments_and_credits_what_was_billed()
    {
        var plan = await PurchaseAsync("Tênis", 900m, 3);
        await AdvanceUntilFutureCountAsync(plan, 2);

        await using var owner = As();
        (await owner.HandleAsync<RefundInstallmentPlanCommand, Result>(new RefundInstallmentPlanCommand(plan, RefundBilled: true))).IsSuccess.ShouldBeTrue();
        (await owner.HandleAsync<RefundInstallmentPlanCommand, Result>(new RefundInstallmentPlanCommand(plan, true))).Error.ShouldBe(CreditCardErrors.PlanCanceled);

        var view = (await QueryAsync(owner, new GetInstallmentPlanQuery(plan))).Value;
        view.IsCanceled.ShouldBeTrue();
        view.Lines.Count(l => l.Stage == InstallmentStage.Canceled).ShouldBe(2);
        await using var read = db.CreateContext(_family.Id);
        (await read.Set<Transaction>().Where(t => t.Type == TransactionType.Refund && t.Description == "Estorno: Tênis").SumAsync(t => t.Amount.Amount, TestContext.Current.CancellationToken)).ShouldBe(300m);

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id);
        (await QueryAsync(foreign, new GetInstallmentPlanQuery(plan))).Error.ShouldBe(CreditCardErrors.PlanNotFound);
    }

    private async Task<Guid> PurchaseAsync(string description, decimal amount, int installments)
    {
        await using var owner = As();
        (await owner.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(_card, description, amount, new DateOnly(2026, 11, 22), _electronics, installments))).IsSuccess.ShouldBeTrue();
        await using var read = db.CreateContext(_family.Id);
        return await read.Set<InstallmentPlan>().Where(p => p.Description == description).Select(p => p.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    private async Task AdvanceUntilFutureCountAsync(Guid plan, int future)
    {
        for (var i = 0; i < 12; i++)
        {
            await using var owner = As();
            if ((await QueryAsync(owner, new GetInstallmentPlanQuery(plan))).Value.FutureCount == future)
            {
                return;
            }

            _clock.Advance(TimeSpan.FromDays(31));
        }

        throw new InvalidOperationException("Não chegou ao número de parcelas futuras esperado.");
    }

    private AsyncServiceScope As() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

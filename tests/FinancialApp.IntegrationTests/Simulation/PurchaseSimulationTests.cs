using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Simulation;
using FinancialApp.Domain.Accounts;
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

namespace FinancialApp.IntegrationTests.Simulation;

/// <summary>T-206 (FIN-107/108): três cenários, nada gravado, qualquer papel simula, cartão de outro espaço não serve.</summary>
public sealed class PurchaseSimulationTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 22, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_viewer.Id, WorkspaceRole.Viewer));
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin107_and_Fin108_compare_cash_card_and_later_without_writing()
    {
        Guid card;
        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 3000m, new DateOnly(2026, 11, 1)))).IsSuccess.ShouldBeTrue();
            card = (await owner.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa", CardBrand.Visa, 8000m, 3, 10))).Value;
        }

        int before;
        await using (var read = db.CreateContext(_family.Id))
        {
            before = await read.Set<Transaction>().CountAsync(TestContext.Current.CancellationToken);
        }

        await using (var viewer = As(_viewer))
        {
            var view = (await QueryAsync(viewer, new GetPurchaseSimulationQuery("Notebook", 5000m, CreditCardId: card, Installments: 10, DelayMonths: 4))).Value;

            view.Result.Scenarios.Select(s => s.Key).ShouldBe(["now", "card", "later"]);
            var now = view.Result.Scenarios[0];
            now.FirstDeficit.ShouldNotBeNull("3.000 na conta e 5.000 à vista");
            now.FirstDeficit.Date.ShouldBe(new DateOnly(2026, 11, 22));
            now.FirstDeficit.Balance.ShouldBe(-2000m);

            var installments = view.Result.Scenarios[1];
            installments.PaymentMonths.ShouldBe(10);
            installments.LargestMonthlyPayment.ShouldBe(500m);
            installments.FirstPayment.ShouldBe(new DateOnly(2026, 12, 10), "compra em 22/11 cai na fatura que fecha em 03/12");
            installments.FirstDeficit.ShouldNotBeNull();
            installments.FirstDeficit.Date.ShouldBe(new DateOnly(2027, 6, 10), "3.000 cobrem as 6 primeiras parcelas; a 7ª deixa o saldo em −500");
            installments.FirstDeficit.Balance.ShouldBe(-500m);

            var later = view.Result.Scenarios[2];
            later.FirstPayment.ShouldBe(new DateOnly(2027, 3, 22));
            view.Result.BaseFirstDeficit.ShouldBeNull();
        }

        await using (var read = db.CreateContext(_family.Id))
        {
            (await read.Set<Transaction>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(before, "simular não grava nada");
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            (await QueryAsync(foreign, new GetPurchaseSimulationQuery("Notebook", 5000m, CreditCardId: card, Installments: 10))).Error.ShouldBe(CreditCardErrors.NotFound);
            (await QueryAsync(foreign, new GetPurchaseSimulationQuery("", 0m))).Error.Type.ShouldBe(ErrorType.Validation);
        }
    }

    private AsyncServiceScope As(ApplicationUser user) => ActingAs.Scope(_factory, user.Id, _family.Id);

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

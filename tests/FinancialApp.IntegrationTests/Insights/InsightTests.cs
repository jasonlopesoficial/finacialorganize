using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Insights;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.Insights;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Insights;

/// <summary>T-207 (FIN-073): gasto acima do padrão, deduplicação, "não mostrar de novo", papéis e isolamento. T-302 (FIN-075): fatura × renda.</summary>
public sealed class InsightTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;
    private Guid _account;
    private Guid _delivery;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member), (_viewer.Id, WorkspaceRole.Viewer));
        await using var owner = As(_owner);
        await owner.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _account = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 50_000m, new DateOnly(2026, 11, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _delivery = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao.delivery").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Spend_up_insight_is_generated_once_and_can_be_silenced_for_the_category()
    {
        foreach (var (year, month) in new[] { (2026, 11), (2026, 12), (2027, 1) })
        {
            await Paid(250m, new DateOnly(year, month, 10));
        }

        await Paid(330m, new DateOnly(2027, 2, 27));
        _clock.SetUtcNow(new DateTimeOffset(2027, 2, 28, 15, 0, 0, TimeSpan.Zero));

        await using (var viewer = As(_viewer))
        {
            (await viewer.HandleAsync<RefreshInsightsCommand, Result<int>>(new RefreshInsightsCommand())).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using (var member = As(_member))
        {
            (await member.HandleAsync<RefreshInsightsCommand, Result<int>>(new RefreshInsightsCommand())).Value.ShouldBe(1);
            (await member.HandleAsync<RefreshInsightsCommand, Result<int>>(new RefreshInsightsCommand())).Value.ShouldBe(0, "mesma chave: não repete");
        }

        Guid insightId;
        await using (var viewer = As(_viewer))
        {
            var list = (await QueryAsync(viewer, new GetInsightsQuery())).Value;
            var insight = list.Items.ShouldHaveSingleItem();
            insight.Message.ShouldBe("Seus gastos com Delivery aumentaram 32% em relação à média dos últimos 3 meses (R$ 330,00 contra R$ 250,00).");
            insight.IsNew.ShouldBeTrue();
            list.CanAct.ShouldBeFalse();
            insightId = insight.Id;
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            (await QueryAsync(foreign, new GetInsightsQuery())).Value.Items.ShouldBeEmpty();
            (await foreign.HandleAsync<DismissInsightCommand, Result>(new DismissInsightCommand(insightId))).Error.ShouldBe(FinancialApp.Domain.Insights.InsightErrors.NotFound);
        }

        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<DismissInsightCommand, Result>(new DismissInsightCommand(insightId, ForSubject: true))).IsSuccess.ShouldBeTrue();
            (await QueryAsync(owner, new GetInsightsQuery())).Value.Items.ShouldBeEmpty();
        }

        // Março: o gasto sobe de novo, mas a pessoa pediu para não mostrar mais nesta categoria.
        await Paid(600m, new DateOnly(2027, 3, 20));
        _clock.SetUtcNow(new DateTimeOffset(2027, 3, 31, 15, 0, 0, TimeSpan.Zero));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<InsightJob>().RunAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        }
    }

    [Fact]
    public async Task Fin075_closed_invoice_of_2100_against_income_of_5000_shows_42_percent()
    {
        Guid card;
        Guid salary;
        await using (var read = db.CreateContext(_family.Id))
        {
            salary = await read.Set<Category>().Where(c => c.SystemKey == "income.salario.salario").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        await using (var owner = As(_owner))
        {
            card = (await owner.HandleAsync<FinancialApp.Application.CreditCards.CreateCreditCardCommand, Result<Guid>>(
                new FinancialApp.Application.CreditCards.CreateCreditCardCommand("Nubank", FinancialApp.Domain.CreditCards.CardBrand.Mastercard, 8000m, 5, 15))).Value;
        }

        foreach (var month in new[] { new DateOnly(2026, 11, 2), new DateOnly(2026, 12, 2), new DateOnly(2027, 1, 2) })
        {
            _clock.SetUtcNow(new DateTimeOffset(month.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero));
            await using var owner = As(_owner);
            (await owner.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Income, "Salário", 5000m, month, true, _account, salary))).IsSuccess.ShouldBeTrue();
        }

        // Compra em 20/01 entra na fatura que fecha em 05/02.
        _clock.SetUtcNow(new DateTimeOffset(2027, 1, 20, 15, 0, 0, TimeSpan.Zero));
        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<FinancialApp.Application.CreditCards.CreateCardPurchaseCommand, Result<Guid>>(
                new FinancialApp.Application.CreditCards.CreateCardPurchaseCommand(card, "Viagem", 2100m, new DateOnly(2027, 1, 20), _delivery))).IsSuccess.ShouldBeTrue();
        }

        _clock.SetUtcNow(new DateTimeOffset(2027, 2, 8, 15, 0, 0, TimeSpan.Zero));
        await using var scope = As(_owner);
        (await scope.HandleAsync<RefreshInsightsCommand, Result<int>>(new RefreshInsightsCommand())).IsSuccess.ShouldBeTrue();
        var insight = (await QueryAsync(scope, new GetInsightsQuery())).Value.Items.Single(i => i.Code == "CARD_INVOICE_INCOME_RATIO");
        insight.Message.ShouldBe("Sua fatura do Nubank fechou em R$ 2.100,00 e representa 42% da renda média mensal (R$ 5.000,00).");
        insight.Link.ShouldBe($"cartoes/{card}");
    }

    private async Task Paid(decimal amount, DateOnly date)
    {
        _clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero));
        await using var owner = As(_owner);
        (await owner.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "iFood", amount, date, true, _account, _delivery))).IsSuccess.ShouldBeTrue();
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

using System.Diagnostics;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Dashboard;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Dashboard;

public sealed class DashboardTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 11, 20);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 20, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;
    private Dictionary<string, Guid> _categories = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "juliana@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família");
        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Empty_workspace_shows_checklist_never_an_empty_screen()
    {
        await using var scope = Owner();
        var view = (await QueryAsync(scope, new GetDashboardQuery())).Value;

        view.Checklist.Visible.ShouldBeTrue();
        view.Checklist.Next.ShouldBe(ChecklistItem.AddAccount);
        view.Checklist.Completed.ShouldBe(1);
        view.Checklist.Total.ShouldBe(8);
        view.AvailableBalance.ShouldBe(0m);
        view.UpcomingBills.ShouldBeEmpty();
        view.FirstName.ShouldBe("Pessoa");
    }

    [Fact]
    public async Task Fin095_progress_highlights_add_card_then_skip_and_dismiss()
    {
        await using var scope = Owner();
        await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 1000m));

        var checklist = (await QueryAsync(scope, new GetDashboardQuery())).Value.Checklist;
        checklist.Items.Single(i => i.Item == ChecklistItem.AddAccount).State.ShouldBe(ChecklistItemState.Done);
        checklist.Next.ShouldBe(ChecklistItem.AddCreditCard);

        (await scope.HandleAsync<SkipChecklistItemCommand, Result>(new SkipChecklistItemCommand(ChecklistItem.AddCreditCard))).IsSuccess.ShouldBeTrue();
        checklist = (await QueryAsync(scope, new GetDashboardQuery())).Value.Checklist;
        checklist.Items.Single(i => i.Item == ChecklistItem.AddCreditCard).State.ShouldBe(ChecklistItemState.Skipped);
        checklist.Next.ShouldBe(ChecklistItem.RegisterIncome);
        (await scope.HandleAsync<SkipChecklistItemCommand, Result>(new SkipChecklistItemCommand(ChecklistItem.RegisterIncome))).IsFailure.ShouldBeTrue();

        await scope.HandleAsync<DismissChecklistCommand, Result>(new DismissChecklistCommand());
        (await QueryAsync(scope, new GetDashboardQuery())).Value.Checklist.Visible.ShouldBeFalse();
    }

    [Fact]
    public async Task Fin112_balance_month_upcoming_bills_cards_and_budget()
    {
        await using var scope = Owner();
        var itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 5000m, new DateOnly(2026, 11, 1)))).Value;
        await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Corretora", AccountType.Investment, 20_000m, new DateOnly(2026, 11, 1)));
        var groceries = _categories["expense.alimentacao.supermercado"];

        await Tx(scope, TransactionType.Income, "Salário", 8000m, new DateOnly(2026, 11, 5), true, itau, _categories["income.salario.salario"]);
        await Tx(scope, TransactionType.Expense, "Mercado", 700m, new DateOnly(2026, 11, 10), true, itau, groceries);
        await Tx(scope, TransactionType.Expense, "Internet", 120m, new DateOnly(2026, 11, 18), false, itau, _categories["expense.moradia.internet"]);
        await Tx(scope, TransactionType.Expense, "Condomínio", 850m, new DateOnly(2026, 11, 25), false, itau, _categories["expense.moradia.condominio"]);
        await Tx(scope, TransactionType.Expense, "IPTU", 300m, new DateOnly(2026, 12, 15), false, itau, _categories["expense.moradia.iptu"]);
        await scope.HandleAsync<AdjustAccountBalanceCommand, Result<Guid>>(new AdjustAccountBalanceCommand(itau, 12_000m));

        var card = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Nubank", CardBrand.Mastercard, 8000m, 28, 5))).Value;
        await scope.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(card, "TV", 3000m, new DateOnly(2026, 11, 15), _categories["expense.compras.eletronicos"], 3));
        await scope.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(new DateOnly(2026, 11, 1), _categories["expense.alimentacao"], 1000m));

        var view = (await QueryAsync(scope, new GetDashboardQuery())).Value;
        view.Today.ShouldBe(Today);
        view.AvailableBalance.ShouldBe(12_000m, "investimento fora do disponível; ajuste de saldo aplicado");
        view.AccountCount.ShouldBe(2);
        view.MonthIncome.ShouldBe(8000m);
        view.MonthExpense.ShouldBe(700m + 120m + 850m, "pendentes contam; ajuste não; 1ª parcela da TV é da fatura de dezembro (fecha 28/11)");
        view.UpcomingBills.Select(b => b.Description).ShouldBe(["Internet", "Condomínio"], "atrasada primeiro; IPTU fora dos 7 dias");
        view.UpcomingBills[0].IsOverdue.ShouldBeTrue();
        view.OverdueCount.ShouldBe(1);

        var nubank = view.Cards.ShouldHaveSingleItem();
        nubank.CurrentInvoice.Total.ShouldBe(1000m);
        nubank.Available.ShouldBe(5000m);
        nubank.NextInvoices.Select(i => i.Total).ShouldBe([1000m, 1000m]);

        view.Budget.Exists.ShouldBeTrue();
        view.Budget.TopItems.ShouldHaveSingleItem().UsedPercent.ShouldBe(70m);

        // Gráfico de gastos: subcategorias somam na categoria de 1º nível; mesma base de MonthExpense.
        view.SpendingByCategory!.Select(s => (s.Name, s.Amount)).ShouldBe([("Moradia", 970m), ("Alimentação", 700m)]);
        view.SpendingByCategory!.Sum(s => s.Amount).ShouldBe(view.MonthExpense);

        // Linha do saldo: série diária do fluxo de caixa, de hoje até 30 dias.
        view.BalanceTrend!.ShouldNotBeEmpty();
        view.BalanceTrend!.First().Date.ShouldBeGreaterThanOrEqualTo(Today);
        view.BalanceTrend!.Last().Date.ShouldBeLessThanOrEqualTo(Today.AddDays(DashboardQueryHandler.TrendDays));
        view.Checklist.Next.ShouldBe(ChecklistItem.InformDebts, "conta, cartão, renda e despesas registrados; falta informar dívidas");
    }

    [Fact]
    public async Task Fin112_dashboard_with_5000_transactions_loads_under_1_5_seconds()
    {
        Guid account;
        await using (var scope = Owner())
        {
            account = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 0m, new DateOnly(2024, 1, 1)))).Value;
        }

        await using (var context = db.CreateContext(_family.Id))
        {
            var categories = new[] { _categories["expense.alimentacao.supermercado"], _categories["expense.transporte.combustivel"], _categories["expense.lazer.bares"] };
            var random = new Random(42);
            for (var i = 0; i < 5000; i++)
            {
                var date = new DateOnly(2024, 11, 20).AddDays(random.Next(0, 730));
                context.Add(Transaction.CreateEntry(_family.Id, TransactionType.Expense, $"Gasto {i}", random.Next(1, 50_000) / 100m, date, null, date <= Today ? TransactionStatus.Paid : TransactionStatus.Pending, account, categories[i % 3], null, null).Value);
            }

            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var timings = new List<long>();
        for (var run = 0; run < 6; run++)
        {
            await using var scope = Owner();
            var watch = Stopwatch.StartNew();
            (await QueryAsync(scope, new GetDashboardQuery())).IsSuccess.ShouldBeTrue();
            timings.Add(watch.ElapsedMilliseconds);
        }

        timings.Skip(1).Max().ShouldBeLessThan(1500, $"tempos (ms): {string.Join(", ", timings)}");
    }

    [Fact]
    public async Task Other_workspace_data_never_appears()
    {
        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var scope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Secreta", AccountType.Checking, 99_999m));
            await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Secreto", CardBrand.Visa, 1000m, 5, 15));
            await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
            await using var read = db.CreateContext(other.Id);
            var category = await read.Set<Category>().Where(c => c.SystemKey == "expense.moradia.aluguel").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
            var secret = await read.Set<FinancialApp.Domain.Accounts.Account>().Select(a => a.Id).SingleAsync(TestContext.Current.CancellationToken);
            (await Tx(scope, TransactionType.Expense, "Aluguel secreto", 4000m, Today, true, secret, category)).IsSuccess.ShouldBeTrue();
        }

        await using var mine = Owner();
        var view = (await QueryAsync(mine, new GetDashboardQuery())).Value;
        view.AvailableBalance.ShouldBe(0m);
        view.Cards.ShouldBeEmpty();
        view.SpendingByCategory.ShouldBeEmpty();
        view.Checklist.Next.ShouldBe(ChecklistItem.AddAccount);
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private static Task<Result<Guid>> Tx(AsyncServiceScope scope, TransactionType type, string description, decimal amount, DateOnly date, bool paid, Guid account, Guid category) =>
        scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(type, description, amount, date, paid, account, category));

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

using FinancialApp.Application.Accounts;
using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Dashboard;
using FinancialApp.Application.Notifications;
using FinancialApp.Application.Recurring;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.CashFlow;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.CashFlow;

public sealed class CashFlowTests(PostgresFixture db) : IAsyncLifetime
{
    // 01/11/2026 em Brasília (FIN-064).
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;
    private Dictionary<string, Guid> _categories = null!;
    private Guid _itau;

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
        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 2000m, new DateOnly(2026, 11, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin064_salary_rent_and_invoice()
    {
        await using var scope = Owner();
        await Recurring(scope, TransactionType.Income, "Salário", 5000m, new DateOnly(2026, 11, 5), _categories["income.salario.salario"]);
        await Recurring(scope, TransactionType.Expense, "Aluguel", 1800m, new DateOnly(2026, 11, 5), _categories["expense.moradia.aluguel"]);
        var card = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa Itaú", CardBrand.Visa, 5000m, 3, 10))).Value;
        await scope.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(card, "Compras", 1200m, new DateOnly(2026, 10, 30), _categories["expense.alimentacao.supermercado"]));

        var view = (await QueryAsync(scope, new GetCashFlowQuery(30))).Value;

        view.OpeningBalance.ShouldBe(2000m);
        Balance(view, new DateOnly(2026, 11, 5)).ShouldBe(5200m);
        Balance(view, new DateOnly(2026, 11, 10)).ShouldBe(4000m);
        view.Events.Count(e => e.Kind == CashFlowEventKind.CardInvoice).ShouldBe(1, "compra no cartão só entra pela fatura");
        view.FirstDeficit.ShouldBeNull();
    }

    [Fact]
    public async Task Fin065_deficit_names_the_card_invoice_as_cause()
    {
        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        await using var scope = Owner();
        await scope.HandleAsync<AdjustAccountBalanceCommand, Result<Guid>>(new AdjustAccountBalanceCommand(_itau, 1900m));
        var card = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa Itaú", CardBrand.Visa, 5000m, 11, 18))).Value;
        await scope.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(card, "Viagem", 2300m, new DateOnly(2026, 12, 1), _categories["expense.lazer.viagens"]));

        var view = (await QueryAsync(scope, new GetCashFlowQuery(30))).Value;

        view.FirstDeficit.ShouldNotBeNull();
        view.FirstDeficit.StartDate.ShouldBe(new DateOnly(2026, 12, 18));
        view.FirstDeficit.BalanceAtStart.ShouldBe(-400m);
        view.FirstDeficit.TriggerDescription.ShouldBe("Fatura Visa Itaú (18/12)");
        view.FirstDeficit.TriggerAmount.ShouldBe(2300m);

        (await RunAlertJobAsync()).ShouldBe(1);
        (await RunAlertJobAsync()).ShouldBe(0, "uma notificação por data de déficit");
        var inbox = (await QueryAsync(scope, new GetMyNotificationsQuery())).Value.Items.Single();
        inbox.Title.ShouldBe("Seu saldo poderá ficar negativo em 18/12/2026");
        inbox.Body.ShouldContain("Fatura Visa Itaú (18/12)");
        inbox.Body.ShouldContain("Projeção baseada nos lançamentos e recorrências cadastrados.");
    }

    [Fact]
    public async Task Alert_for_balance_already_negative_today_says_so()
    {
        await using var scope = Owner();
        await scope.HandleAsync<AdjustAccountBalanceCommand, Result<Guid>>(new AdjustAccountBalanceCommand(_itau, -50m));

        (await RunAlertJobAsync()).ShouldBe(1);

        (await QueryAsync(scope, new GetMyNotificationsQuery())).Value.Items.Single().Title.ShouldBe("Seu saldo disponível está negativo hoje");
    }

    [Fact]
    public async Task Fin066_explanation_adds_up_with_sources()
    {
        await using var scope = Owner();
        await Recurring(scope, TransactionType.Income, "Salário", 5000m, new DateOnly(2026, 11, 5), _categories["income.salario.salario"]);
        await Recurring(scope, TransactionType.Expense, "Internet", 120m, new DateOnly(2026, 11, 20), _categories["expense.moradia.internet"]);
        await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "IPTU", 300m, new DateOnly(2026, 11, 25), false, _itau, _categories["expense.moradia.iptu"]));

        var view = (await QueryAsync(scope, new GetCashFlowQuery(30, new DateOnly(2026, 11, 30)))).Value;

        view.ExplainedDate.ShouldBe(new DateOnly(2026, 11, 30));
        view.Explanation[0].Amount.ShouldBe(2000m);
        view.Explanation.Single(l => l.Code == "PROJECTED_INFLOWS").Amount.ShouldBe(5000m);
        var bills = view.Explanation.Single(l => l.Code == "PROJECTED_BILLS");
        bills.Amount.ShouldBe(420m);
        bills.Label.ShouldContain("Internet");
        bills.Label.ShouldContain("IPTU");
        view.Explanation[^1].Amount.ShouldBe(6580m);
        Balance(view, new DateOnly(2026, 11, 30)).ShouldBe(6580m);
    }

    [Fact]
    public async Task Overdue_counts_today_transfers_between_included_accounts_are_neutral_and_virtual_recurrences_do_not_duplicate()
    {
        await using var scope = Owner();
        var wallet = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Carteira", AccountType.Cash, 100m, new DateOnly(2026, 11, 1)))).Value;
        var broker = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Corretora", AccountType.Investment, 10_000m, new DateOnly(2026, 11, 1)))).Value;
        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero));
        await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Atrasada", 50m, new DateOnly(2026, 11, 2), false, _itau, _categories["expense.moradia.gas"]));
        await scope.HandleAsync<CreateTransferCommand, Result<Guid>>(new CreateTransferCommand(_itau, wallet, 300m, new DateOnly(2026, 11, 10), false));
        await scope.HandleAsync<CreateTransferCommand, Result<Guid>>(new CreateTransferCommand(_itau, broker, 400m, new DateOnly(2026, 11, 12), false));
        await Recurring(scope, TransactionType.Expense, "Academia", 100m, new DateOnly(2026, 11, 15), _categories["expense.saude.academia_e_esportes"]);

        var view = (await QueryAsync(scope, new GetCashFlowQuery(60))).Value;

        view.OpeningBalance.ShouldBe(2100m, "investimento fora do disponível");
        view.Events.Single(e => e.Description == "Atrasada").Date.ShouldBe(new DateOnly(2026, 11, 3));
        view.Assumptions.ShouldContain(a => a.Contains("atrasado", StringComparison.Ordinal));
        view.Events.Count(e => e.Description == "Transferência").ShouldBe(1, "só a ida para a corretora (fora do disponível)");
        view.Events.Where(e => e.Description == "Academia").Select(e => e.Date).ShouldBe([new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 15)], "materializadas + virtuais, sem repetir");
    }

    [Fact]
    public async Task Fin113_dashboard_shows_month_forecast()
    {
        await using var scope = Owner();
        await Recurring(scope, TransactionType.Income, "Salário", 5000m, new DateOnly(2026, 11, 5), _categories["income.salario.salario"]);
        await Recurring(scope, TransactionType.Expense, "Aluguel", 5300m, new DateOnly(2026, 11, 10), _categories["expense.moradia.aluguel"]);

        var forecast = (await QueryAsync(scope, new GetDashboardQuery())).Value.Forecast!;

        forecast.ExpectedIncome.ShouldBe(5000m);
        forecast.ExpectedExpense.ShouldBe(5300m);
        (forecast.ExpectedIncome - forecast.ExpectedExpense).ShouldBe(-300m);
        forecast.ProjectedEndOfMonthBalance.ShouldBe(1700m);
    }

    [Fact]
    public async Task Fin067_twelve_months_use_the_variable_average_and_ignore_other_workspaces()
    {
        await using (var scope = Owner())
        {
            await Paid(scope, TransactionType.Expense, "Mercado", 900m, new DateOnly(2026, 11, 20), "expense.alimentacao.supermercado");
            await Paid(scope, TransactionType.Expense, "Mercado", 1200m, new DateOnly(2026, 12, 20), "expense.alimentacao.supermercado");
            await Paid(scope, TransactionType.Income, "Freela", 600m, new DateOnly(2026, 12, 22), "income.salario.salario");
            await Paid(scope, TransactionType.Expense, "Mercado", 1500m, new DateOnly(2027, 1, 20), "expense.alimentacao.supermercado");
            var card = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa Itaú", CardBrand.Visa, 5000m, 3, 10))).Value;
            (await scope.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(card, "Geladeira", 3000m, new DateOnly(2026, 12, 15), _categories["expense.moradia.aluguel"], Installments: 10))).IsSuccess.ShouldBeTrue();
        }

        // Outro workspace do mesmo dono, com gastos que não podem entrar na média.
        var other = await TestWorkspaces.CreateAsync(db, _owner.Id, "Pessoal");
        await using (var scope = ActingAs.Scope(_factory, _owner.Id, other.Id))
        {
            await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
            var account = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Nubank", AccountType.Checking, 50_000m, new DateOnly(2026, 11, 1)))).Value;
            await using var read = db.CreateContext(other.Id);
            var category = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao.supermercado").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
            await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Outro", 30_000m, new DateOnly(2026, 12, 10), true, account, category));
        }

        _clock.SetUtcNow(new DateTimeOffset(2027, 2, 10, 15, 0, 0, TimeSpan.Zero));
        await using var owner = Owner();
        await Recurring(owner, TransactionType.Income, "Salário", 5000m, new DateOnly(2027, 3, 5), _categories["income.salario.salario"]);
        await Recurring(owner, TransactionType.Expense, "Aluguel", 1800m, new DateOnly(2027, 3, 5), _categories["expense.moradia.aluguel"]);

        var view = (await QueryAsync(owner, new GetCashFlowOutlookQuery(12))).Value;

        view.Baseline.ShouldBe(new VariableBaseline(3, 1200m, 200m), "(900 + 1200 + 1500) / 3; parcelas do cartão e o outro workspace ficam fora");
        view.OpeningBalance.ShouldBe(2000m - 900m - 1200m + 600m - 1500m);
        view.HorizonEnd.ShouldBe(new DateOnly(2028, 1, 31));
        view.Months.Count.ShouldBe(12);
        view.Months[0].Month.ShouldBe(new DateOnly(2027, 2, 1));
        view.Months[0].VariableSpending.ShouldBe(0m, "o mês corrente já tem seus gastos lançados");
        var may = view.Months.Single(m => m.Month == new DateOnly(2027, 5, 1));
        may.Income.ShouldBe(5200m);
        may.Bills.ShouldBe(1800m);
        may.VariableSpending.ShouldBe(1200m);
        may.CardInvoices.ShouldBe(300m, "parcela da geladeira");
        may.Net.ShouldBe(1900m);
        for (var i = 1; i < view.Months.Count; i++)
        {
            (view.Months[i].ClosingBalance - view.Months[i - 1].ClosingBalance).ShouldBe(view.Months[i].Net);
        }

        view.Assumptions[0].ShouldContain("média de 3 mês(es) fechado(s)");
    }

    /// <summary>Lançamento pago na data (o relógio anda até ela: não se paga no futuro).</summary>
    private async Task Paid(AsyncServiceScope scope, TransactionType type, string description, decimal amount, DateOnly date, string category)
    {
        _clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero));
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(type, description, amount, date, true, _itau, _categories[category]))).IsSuccess.ShouldBeTrue();
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private Task<Result<Guid>> Recurring(AsyncServiceScope scope, TransactionType type, string description, decimal amount, DateOnly start, Guid category) =>
        scope.HandleAsync<CreateRecurringCommand, Result<Guid>>(new CreateRecurringCommand(new RecurringFields(type, description, amount, false, category, _itau, null, RecurrenceFrequency.Monthly, 1, start)));

    private async Task<int> RunAlertJobAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CashFlowAlertJob>().RunAsync(TestContext.Current.CancellationToken);
    }

    private static decimal Balance(CashFlowView view, DateOnly day) => view.Daily.Single(d => d.Date == day).ClosingBalance;

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

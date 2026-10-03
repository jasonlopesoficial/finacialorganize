using FinancialApp.Application.Accounts;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Notifications;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Budget;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Outbox;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Budgets;

public sealed class BudgetTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly DateOnly November = new(2026, 11, 1);

    // 20/11/2026 em Brasília.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 20, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;
    private Guid _itau;
    private Dictionary<string, Guid> _categories = null!;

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

        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 50_000m, new DateOnly(2026, 1, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private Guid Food => _categories["expense.alimentacao"];

    private Guid Groceries => _categories["expense.alimentacao.supermercado"];

    private Guid Transport => _categories["expense.transporte"];

    private Guid Leisure => _categories["expense.lazer"];

    [Fact]
    public async Task Fin044_items_total_2400()
    {
        await using var scope = Owner();
        await Set(scope, Food, 1200m);
        await Set(scope, Transport, 700m);
        await Set(scope, Leisure, 500m);

        var budget = (await QueryAsync(scope, new GetBudgetQuery(November))).Value;
        budget.Exists.ShouldBeTrue();
        budget.TotalPlanned.ShouldBe(2400m);
        budget.Items.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Fin045_actual_by_competence_includes_card_and_subcategories_and_ignores_card_payment()
    {
        await using var scope = Owner();
        await Set(scope, Food, 1200m);
        await Expense(scope, Groceries, 560m, new DateOnly(2026, 11, 3));
        var card = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa", CardBrand.Visa, 5000m, 3, 10))).Value;
        (await scope.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(card, "Restaurante", 400m, new DateOnly(2026, 11, 10), _categories["expense.alimentacao.restaurantes"]))).IsSuccess.ShouldBeTrue();
        await scope.HandleAsync<PayInvoiceCommand, Result<Guid>>(new PayInvoiceCommand(card, new DateOnly(2026, 12, 1), _itau, 400m));
        await Expense(scope, Groceries, 999m, new DateOnly(2026, 10, 30));

        var food = (await QueryAsync(scope, new GetBudgetQuery(November))).Value.Items.Single();
        food.Actual.ShouldBe(960m);
        food.Remaining.ShouldBe(240m);
        food.UsedPercent.ShouldBe(80m);
        food.State.ShouldBe(BudgetItemState.Warning);
    }

    [Fact]
    public async Task Spending_without_item_shows_as_unbudgeted_and_income_is_a_reference()
    {
        await using var scope = Owner();
        await Set(scope, Food, 1000m);
        await Expense(scope, _categories["expense.pets.racao"], 180m, new DateOnly(2026, 11, 5));
        await Expense(scope, _categories["expense.investimentos.aportes"], 2000m, new DateOnly(2026, 11, 5));
        await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Income, "Salário", 6000m, new DateOnly(2026, 11, 5), true, _itau, _categories["income.salario.salario"]));

        var budget = (await QueryAsync(scope, new GetBudgetQuery(November))).Value;
        budget.Unbudgeted.ShouldHaveSingleItem().CategoryName.ShouldBe("Ração", "investimento não entra no orçamento de gastos (BR-BUD-008)");
        budget.IncomeReference.ShouldBe(6000m);
        budget.Unallocated.ShouldBe(5000m);
        (await scope.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(November, _categories["expense.investimentos"], 100m))).Error.ShouldBe(BudgetErrors.CategoryNotBudgetable);
    }

    [Fact]
    public async Task Fin046_threshold_alerts_notify_members_once()
    {
        await using var scope = Owner();
        await Set(scope, Food, 1200m);
        await Expense(scope, Groceries, 1000m, new DateOnly(2026, 11, 18));
        await DrainOutboxAsync();

        var ownerInbox = (await QueryAsync(scope, new GetMyNotificationsQuery())).Value;
        ownerInbox.Items.ShouldHaveSingleItem().Title.ShouldBe("Alimentação: 80% do orçamento de novembro", "salto de 0 a 83%: só o maior limiar");

        await Expense(scope, Groceries, 90m, new DateOnly(2026, 11, 19));
        await DrainOutboxAsync();
        await Expense(scope, Groceries, 10m, new DateOnly(2026, 11, 19));
        await DrainOutboxAsync();

        var after = (await QueryAsync(scope, new GetMyNotificationsQuery())).Value;
        after.Items.Select(n => n.Title).ShouldBe(["Alimentação: 90% do orçamento de novembro", "Alimentação: 80% do orçamento de novembro"], ignoreOrder: true);
        after.UnreadCount.ShouldBe(2);
        after.Items.Single(n => n.Title.Contains("90%", StringComparison.Ordinal)).Body.ShouldContain("R$ 1.090,00 de R$ 1.200,00");

        await using (var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id))
        {
            (await QueryAsync(viewer, new GetMyNotificationsQuery())).Value.UnreadCount.ShouldBe(2, "todo membro com acesso de leitura recebe");
        }

        await using var read = db.CreateContext(_family.Id);
        (await read.Set<BudgetAlert>().Select(a => new { a.Threshold, a.Notified }).OrderBy(a => a.Threshold).ToListAsync(TestContext.Current.CancellationToken))
            .Select(a => (a.Threshold, a.Notified)).ShouldBe([(70, false), (80, true), (90, true)]);
    }

    [Fact]
    public async Task Fin079_unread_counter_and_mark_read()
    {
        await using var scope = Owner();
        await Set(scope, Food, 100m);
        await Expense(scope, Groceries, 75m, new DateOnly(2026, 11, 18));
        await DrainOutboxAsync();
        await Expense(scope, Groceries, 10m, new DateOnly(2026, 11, 18));
        await DrainOutboxAsync();
        await Expense(scope, Groceries, 20m, new DateOnly(2026, 11, 18));
        await DrainOutboxAsync();

        var inbox = (await QueryAsync(scope, new GetMyNotificationsQuery())).Value;
        inbox.UnreadCount.ShouldBe(3);
        (await scope.HandleAsync<MarkNotificationReadCommand, Result>(new MarkNotificationReadCommand(inbox.Items[0].Id))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetMyNotificationsQuery())).Value.UnreadCount.ShouldBe(2);

        await using (var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id))
        {
            (await viewer.HandleAsync<MarkNotificationReadCommand, Result>(new MarkNotificationReadCommand(inbox.Items[1].Id))).Error.Code.ShouldBe("Notification.NotFound", "notificação de outra pessoa");
        }

        (await scope.HandleAsync<MarkAllNotificationsReadCommand, Result>(new MarkAllNotificationsReadCommand())).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetMyNotificationsQuery())).Value.UnreadCount.ShouldBe(0);
    }

    [Fact]
    public async Task Past_month_and_future_installments_do_not_alert()
    {
        await using var scope = Owner();
        await Set(scope, Food, 100m, new DateOnly(2026, 10, 1));
        await Expense(scope, Groceries, 150m, new DateOnly(2026, 10, 15));
        await DrainOutboxAsync();

        (await QueryAsync(scope, new GetMyNotificationsQuery())).Value.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Fin047_copy_previous_month_and_suggest_from_three_months()
    {
        await using var scope = Owner();
        await Set(scope, Food, 1200m, new DateOnly(2026, 10, 1));
        await Set(scope, Leisure, 300m, new DateOnly(2026, 10, 1));

        (await scope.HandleAsync<CreateBudgetCommand, Result<int>>(new CreateBudgetCommand(November, BudgetStart.CopyPrevious))).Value.ShouldBe(2);
        (await QueryAsync(scope, new GetBudgetQuery(November))).Value.TotalPlanned.ShouldBe(1500m);
        (await scope.HandleAsync<CreateBudgetCommand, Result<int>>(new CreateBudgetCommand(November, BudgetStart.Blank))).Error.ShouldBe(BudgetErrors.AlreadyExists);

        // docs/17 §5: Alimentação 1.180 / 1.320 / 1.050 → mediana 1.180; Lazer 0 / 210 / 340 → 210.
        foreach (var (month, food, leisure) in new[] { (9, 1180m, 0m), (10, 1320m, 210m), (11, 1050m, 340m) })
        {
            await Expense(scope, Groceries, food, new DateOnly(2026, month, 10));
            if (leisure > 0m)
            {
                await Expense(scope, _categories["expense.lazer.bares"], leisure, new DateOnly(2026, month, 12));
            }
        }

        var december = new DateOnly(2026, 12, 1);
        (await scope.HandleAsync<CreateBudgetCommand, Result<int>>(new CreateBudgetCommand(december, BudgetStart.Suggested))).Value.ShouldBe(2);
        var suggested = (await QueryAsync(scope, new GetBudgetQuery(december))).Value.Items;
        suggested.Single(i => i.CategoryId == Food).Planned.ShouldBe(1180m);
        suggested.Single(i => i.CategoryId == Leisure).Planned.ShouldBe(210m);

        (await scope.HandleAsync<CreateBudgetCommand, Result<int>>(new CreateBudgetCommand(new DateOnly(2026, 3, 1), BudgetStart.Suggested))).Error.ShouldBe(BudgetErrors.NoHistory);
    }

    [Fact]
    public async Task Viewer_cannot_manage_and_other_workspace_budget_is_invisible()
    {
        await using (var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id))
        {
            (await viewer.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(November, Food, 10m))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await QueryAsync(viewer, new GetBudgetQuery(November))).Value.CanManage.ShouldBeFalse();
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var scope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
            await using var read = db.CreateContext(other.Id);
            var foreignFood = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
            (await scope.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(November, foreignFood, 999m))).IsSuccess.ShouldBeTrue();
        }

        await using var mine = Owner();
        var budget = (await QueryAsync(mine, new GetBudgetQuery(November))).Value;
        budget.Exists.ShouldBeFalse();
        (await mine.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(November, Guid.CreateVersion7(), 10m))).Error.ShouldBe(BudgetErrors.CategoryNotBudgetable);
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private Task<Result> Set(AsyncServiceScope scope, Guid category, decimal planned, DateOnly? month = null) =>
        scope.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(month ?? November, category, planned));

    private Task<Result<Guid>> Expense(AsyncServiceScope scope, Guid category, decimal amount, DateOnly date) =>
        scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Gasto", amount, date, true, _itau, category));

    private async Task DrainOutboxAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        while (await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(TestContext.Current.CancellationToken) > 0)
        {
        }
    }

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

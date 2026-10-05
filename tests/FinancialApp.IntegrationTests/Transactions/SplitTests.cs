using FinancialApp.Application.Accounts;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Reports;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Transactions;

/// <summary>FIN-033: a divisão vale no orçamento, nos relatórios e no filtro; arquivar remapeia partes; isolamento.</summary>
public sealed class SplitTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 10, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;
    private Dictionary<string, Guid> _categories = null!;
    private Guid _account;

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
        _account = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 5000m, new DateOnly(2026, 11, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Split_purchase_counts_each_part_in_its_category()
    {
        var market = _categories["expense.alimentacao.supermercado"];
        var cleaning = _categories["expense.moradia.manutencao_e_reparos"];
        var month = new DateOnly(2026, 11, 1);
        await using var owner = As();
        var id = (await owner.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Mercado", 300m, new DateOnly(2026, 11, 10), true, _account, market))).Value;

        (await owner.HandleAsync<SplitTransactionCommand, Result>(new SplitTransactionCommand(id, [new(market, 200m), new(cleaning, 90m)]))).Error.Message.ShouldContain("diferença de R$ 10,00");
        (await owner.HandleAsync<SplitTransactionCommand, Result>(new SplitTransactionCommand(id, [new(market, 200m), new(cleaning, 100m)]))).IsSuccess.ShouldBeTrue();

        (await owner.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(month, _categories["expense.alimentacao"], 1000m))).IsSuccess.ShouldBeTrue();
        (await owner.HandleAsync<SetBudgetItemCommand, Result>(new SetBudgetItemCommand(month, _categories["expense.moradia"], 1000m))).IsSuccess.ShouldBeTrue();
        var budget = (await QueryAsync(owner, new GetBudgetQuery(month))).Value;
        budget.Items.Single(i => i.CategoryId == _categories["expense.alimentacao"]).Actual.ShouldBe(200m);
        budget.Items.Single(i => i.CategoryId == _categories["expense.moradia"]).Actual.ShouldBe(100m);

        var report = (await QueryAsync(owner, new GetReportQuery(ReportKind.ExpensesByCategory, month, month))).Value;
        report.Rows.Single(r => r.Label == "Alimentação").Cells[0].Value.ShouldBe(200m);
        report.Rows.Single(r => r.Label == "Moradia").Cells[0].Value.ShouldBe(100m);

        var filtered = (await QueryAsync(owner, new GetTransactionsQuery(CategoryId: _categories["expense.moradia"]))).Value;
        var item = filtered.Items.ShouldHaveSingleItem("a parte de Moradia faz o lançamento aparecer no filtro");
        item.Splits!.Count.ShouldBe(2);
        item.Amount.ShouldBe(300m);

        // Arquivar "Manutenção" movendo para "Supermercado" junta as partes e desfaz a divisão.
        (await owner.HandleAsync<ArchiveCategoryCommand, Result<int>>(new ArchiveCategoryCommand(cleaning, market))).IsSuccess.ShouldBeTrue();
        await using (var read = db.CreateContext(_family.Id))
        {
            var transaction = await read.Set<Transaction>().Include(t => t.Splits).SingleAsync(t => t.Id == id, TestContext.Current.CancellationToken);
            transaction.Splits.ShouldBeEmpty();
            transaction.CategoryId.ShouldBe(market);
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id);
        (await foreign.HandleAsync<SplitTransactionCommand, Result>(new SplitTransactionCommand(id, [new(market, 150m), new(cleaning, 150m)]))).Error.ShouldBe(TransactionErrors.NotFound);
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

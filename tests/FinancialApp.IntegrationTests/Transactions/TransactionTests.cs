using System.Net;
using System.Net.Http.Json;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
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
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Transactions;

public sealed class TransactionTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db, configureServices: ActingAs.Enable);
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;
    private DateOnly _today;
    private Guid _itau;
    private Guid _wallet;
    private Guid _groceries;
    private Guid _food;
    private Guid _salary;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member), (_viewer.Id, WorkspaceRole.Viewer));

        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _today = (await QueryAsync(scope, new GetAccountsQuery())).Value.Today;
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 2000m, _today.AddDays(-10)))).Value;
        _wallet = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Carteira", AccountType.Cash, 150m, _today.AddDays(-10)))).Value;

        await using var read = db.CreateContext(_family.Id);
        var categories = await read.Set<Category>().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        _food = categories.Single(c => c.SystemKey == "expense.alimentacao").Id;
        _groceries = categories.Single(c => c.SystemKey == "expense.alimentacao.supermercado").Id;
        _salary = categories.Single(c => c.SystemKey == "income.salario.salario").Id;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin022_current_projected_and_consolidated_balances()
    {
        await using var scope = Owner();
        (await Expense(scope, "Mercado", 300m, _today, paid: true)).IsSuccess.ShouldBeTrue();
        (await Expense(scope, "Conta de luz", 100m, _today, paid: false)).IsSuccess.ShouldBeTrue();

        var overview = (await QueryAsync(scope, new GetAccountsQuery())).Value;
        var itau = overview.Accounts.Single(a => a.Name == "Itaú");
        itau.CurrentBalance.ShouldBe(1700m);
        itau.ProjectedBalance.ShouldBe(1600m);
        overview.ConsolidatedCurrent.ShouldBe(1850m);
        overview.ConsolidatedProjected.ShouldBe(1750m);
    }

    [Fact]
    public async Task Paid_before_initial_balance_date_is_already_reflected()
    {
        await using var scope = Owner();
        (await Expense(scope, "Compra antiga", 80m, _today.AddDays(-20), paid: true)).IsSuccess.ShouldBeTrue();
        (await Income(scope, "Salário", 5000m, _today.AddDays(-1), paid: true)).IsSuccess.ShouldBeTrue();

        var itau = (await QueryAsync(scope, new GetAccountsQuery())).Value.Accounts.Single(a => a.Name == "Itaú");
        itau.CurrentBalance.ShouldBe(7000m, "BR-ACC-005: a compra antiga não altera o saldo");
    }

    [Fact]
    public async Task Pay_unpay_and_cancel_move_the_balance()
    {
        await using var scope = Owner();
        var bill = (await Expense(scope, "Internet", 120m, _today.AddDays(-2), paid: false)).Value;
        (await QueryAsync(scope, new GetTransactionsQuery(Status: TransactionStatusFilter.Overdue))).Value.Items.ShouldHaveSingleItem().IsOverdue.ShouldBeTrue();

        (await scope.HandleAsync<PayTransactionCommand, Result>(new PayTransactionCommand(bill))).IsSuccess.ShouldBeTrue();
        (await Balance(scope, "Itaú")).ShouldBe(1880m);
        var paid = (await QueryAsync(scope, new GetTransactionQuery(bill))).Value;
        paid.Date.ShouldBe(_today);
        paid.DueDate.ShouldBe(_today.AddDays(-2));

        (await scope.HandleAsync<UnpayTransactionCommand, Result>(new UnpayTransactionCommand(bill))).IsSuccess.ShouldBeTrue();
        (await Balance(scope, "Itaú")).ShouldBe(2000m);

        (await scope.HandleAsync<CancelTransactionCommand, Result>(new CancelTransactionCommand(bill))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetAccountsQuery())).Value.Accounts.Single(a => a.Name == "Itaú").ProjectedBalance.ShouldBe(2000m, "cancelada não tem efeito (BR-TXN-015)");
    }

    [Fact]
    public async Task Transfer_moves_money_without_changing_consolidated_and_legs_change_together()
    {
        await using var scope = Owner();
        var group = (await scope.HandleAsync<CreateTransferCommand, Result<Guid>>(new CreateTransferCommand(_itau, _wallet, 500m, _today, Paid: true))).Value;

        var overview = (await QueryAsync(scope, new GetAccountsQuery())).Value;
        overview.Accounts.Single(a => a.Name == "Itaú").CurrentBalance.ShouldBe(1500m);
        overview.Accounts.Single(a => a.Name == "Carteira").CurrentBalance.ShouldBe(650m);
        overview.ConsolidatedCurrent.ShouldBe(2150m);

        (await scope.HandleAsync<UpdateTransferCommand, Result>(new UpdateTransferCommand(group, _itau, _wallet, 200m, _today))).IsSuccess.ShouldBeTrue();
        (await Balance(scope, "Carteira")).ShouldBe(350m);

        var page = (await QueryAsync(scope, new GetTransactionsQuery(View: TransactionView.Transfers))).Value;
        page.Items.Count.ShouldBe(2);
        page.Items.Single(i => i.AccountName == "Itaú").CounterpartAccountName.ShouldBe("Carteira");
        page.Totals.ShouldBe(new TransactionTotals(0m, 0m), "transferência não é receita nem despesa");

        (await scope.HandleAsync<DeleteTransactionCommand, Result>(new DeleteTransactionCommand(page.Items[0].Id))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetTransactionsQuery())).Value.Items.ShouldBeEmpty("as duas pontas saem juntas");
        (await Balance(scope, "Itaú")).ShouldBe(2000m);
    }

    [Fact]
    public async Task Invalid_entries_are_rejected()
    {
        await using var scope = Owner();
        (await Expense(scope, "Futuro pago", 10m, _today.AddDays(2), paid: true)).Error.ShouldBe(TransactionErrors.PaidInFuture);
        (await Expense(scope, "Futuro pendente", 10m, _today.AddDays(2), paid: false)).IsSuccess.ShouldBeTrue();
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Errada", 10m, _today, true, _itau, _salary))).Error.ShouldBe(TransactionErrors.CategoryKindMismatch);
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Zero", 0m, _today, true, _itau, _groceries))).Error.Type.ShouldBe(ErrorType.Validation);

        Guid systemCategory;
        await using (var read = db.CreateContext(_family.Id))
        {
            systemCategory = await read.Set<Category>().Where(c => c.SystemKey == DefaultCategories.BalanceAdjustmentOut).Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Manual", 10m, _today, true, _itau, systemCategory))).Error.ShouldBe(TransactionErrors.CategoryNotFound, "BR-CAT-004");

        await scope.HandleAsync<ArchiveAccountCommand, Result>(new ArchiveAccountCommand(_wallet));
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Arquivada", 10m, _today, true, _wallet, _groceries))).Error.ShouldBe(TransactionErrors.AccountNotFound);
    }

    [Fact]
    public async Task Member_changes_only_own_transactions_and_viewer_nothing()
    {
        Guid ownerExpense;
        await using (var owner = Owner())
        {
            ownerExpense = (await Expense(owner, "Do dono", 50m, _today, paid: true)).Value;
        }

        await using (var member = ActingAs.Scope(_factory, _member.Id, _family.Id))
        {
            var mine = (await Expense(member, "Do membro", 30m, _today, paid: false)).Value;
            (await member.HandleAsync<PayTransactionCommand, Result>(new PayTransactionCommand(mine))).IsSuccess.ShouldBeTrue();
            (await member.HandleAsync<DeleteTransactionCommand, Result>(new DeleteTransactionCommand(ownerExpense))).Error.ShouldBe(TransactionErrors.NotOwner);
            (await member.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(ownerExpense, "Mudei", 1m, _today, _itau, _groceries))).Error.ShouldBe(TransactionErrors.NotOwner);

            var page = (await QueryAsync(member, new GetTransactionsQuery())).Value;
            page.Items.Single(i => i.Id == mine).CanModify.ShouldBeTrue();
            page.Items.Single(i => i.Id == ownerExpense).CanModify.ShouldBeFalse();
        }

        await using var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id);
        (await Expense(viewer, "Do leitor", 10m, _today, paid: true)).Error.Code.ShouldBe("Workspace.PermissionDenied");
        (await QueryAsync(viewer, new GetTransactionsQuery())).Value.CanCreate.ShouldBeFalse();
    }

    [Fact]
    public async Task Other_workspace_accounts_categories_and_transactions_are_out_of_reach()
    {
        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        Guid foreignAccount;
        Guid foreignCategory;
        Guid foreignTransaction;
        await using (var scope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
            foreignAccount = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Secreta", AccountType.Checking, 0m))).Value;
            await using var read = db.CreateContext(other.Id);
            foreignCategory = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao.supermercado").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
            foreignTransaction = (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Segredo", 99m, _today, true, foreignAccount, foreignCategory))).Value;
        }

        await using var mine = Owner();
        (await mine.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "x", 1m, _today, true, foreignAccount, _groceries))).Error.ShouldBe(TransactionErrors.AccountNotFound);
        (await mine.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "x", 1m, _today, true, _itau, foreignCategory))).Error.ShouldBe(TransactionErrors.CategoryNotFound);
        (await mine.HandleAsync<CreateTransferCommand, Result<Guid>>(new CreateTransferCommand(_itau, foreignAccount, 1m, _today, true))).Error.ShouldBe(TransactionErrors.AccountNotFound);
        (await QueryAsync(mine, new GetTransactionQuery(foreignTransaction))).Error.ShouldBe(TransactionErrors.NotFound);
        (await mine.HandleAsync<DeleteTransactionCommand, Result>(new DeleteTransactionCommand(foreignTransaction))).Error.ShouldBe(TransactionErrors.NotFound);
        (await QueryAsync(mine, new GetTransactionsQuery())).Value.Total.ShouldBe(0);
    }

    [Fact]
    public async Task List_filters_search_categories_tags_and_totals()
    {
        await using var scope = Owner();
        await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Pão de Açúcar", 250.30m, _today, true, _itau, _groceries, Tags: ["Mercado", "casa"]));
        await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Padaria", 12.50m, _today, false, _itau, _food, Tags: ["mercado"]));
        await Income(scope, "Salário", 5000m, _today, paid: false);

        (await QueryAsync(scope, new GetTransactionsQuery(Search: "pao de acucar"))).Value.Items.ShouldHaveSingleItem();
        (await QueryAsync(scope, new GetTransactionsQuery(CategoryId: _food))).Value.Total.ShouldBe(2, "a principal inclui as subcategorias");
        (await QueryAsync(scope, new GetTransactionsQuery(View: TransactionView.ToPay))).Value.Items.ShouldHaveSingleItem().Description.ShouldBe("Padaria");
        (await QueryAsync(scope, new GetTransactionsQuery(View: TransactionView.ToReceive))).Value.Items.ShouldHaveSingleItem().Description.ShouldBe("Salário");

        var tags = (await QueryAsync(scope, new GetTagsQuery())).Value;
        tags.Select(t => t.Name).ShouldBe(["casa", "Mercado"], "nome único sem diferenciar maiúsculas (BR-CAT-008)");
        var mercado = tags.Single(t => t.Name == "Mercado");
        mercado.Usage.ShouldBe(2);
        (await QueryAsync(scope, new GetTransactionsQuery(TagId: mercado.Id))).Value.Total.ShouldBe(2);

        var all = (await QueryAsync(scope, new GetTransactionsQuery(PageSize: 2))).Value;
        all.Total.ShouldBe(3);
        all.Items.Count.ShouldBe(2);
        all.Totals.ShouldBe(new TransactionTotals(5000m, 262.80m));

        (await scope.HandleAsync<DeleteTagCommand, Result>(new DeleteTagCommand(mercado.Id))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetTransactionsQuery(Search: "padaria"))).Value.Items.Single().Tags.ShouldBeEmpty();
    }

    [Fact]
    public async Task Balance_adjustment_creates_system_entry_and_matches_reality()
    {
        await using var scope = Owner();
        await Expense(scope, "Mercado", 300m, _today, paid: true);

        (await scope.HandleAsync<AdjustAccountBalanceCommand, Result<Guid>>(new AdjustAccountBalanceCommand(_itau, 1650m))).IsSuccess.ShouldBeTrue();
        (await Balance(scope, "Itaú")).ShouldBe(1650m);
        var adjustment = (await QueryAsync(scope, new GetTransactionsQuery(Search: "ajuste"))).Value.Items.Single();
        adjustment.Amount.ShouldBe(50m);
        adjustment.Type.ShouldBe(TransactionType.Expense);
        adjustment.Source.ShouldBe(TransactionSource.System);

        (await QueryAsync(scope, new GetTransactionsQuery())).Value.Totals.Expense.ShouldBe(300m, "ajuste não é despesa (BR-ACC-007)");
        (await scope.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(adjustment.Id, "Mudei", 1m, _today, _itau, _groceries))).Error.ShouldBe(TransactionErrors.SystemGenerated);

        (await scope.HandleAsync<AdjustAccountBalanceCommand, Result<Guid>>(new AdjustAccountBalanceCommand(_itau, 1650m))).Error.Code.ShouldBe("Account.BalanceAlreadyMatches");
        (await scope.HandleAsync<AdjustAccountBalanceCommand, Result<Guid>>(new AdjustAccountBalanceCommand(_itau, 1700m))).IsSuccess.ShouldBeTrue();
        (await Balance(scope, "Itaú")).ShouldBe(1700m);
    }

    [Fact]
    public async Task Account_with_transactions_cannot_be_deleted()
    {
        await using var scope = Owner();
        await Expense(scope, "Mercado", 10m, _today, paid: true);

        (await scope.HandleAsync<DeleteAccountCommand, Result>(new DeleteAccountCommand(_itau))).Error.ShouldBe(AccountErrors.HasTransactions);
        (await scope.HandleAsync<DeleteAccountCommand, Result>(new DeleteAccountCommand(_wallet))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Archiving_category_can_move_its_transactions()
    {
        await using var scope = Owner();
        var snacks = (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Lanches", CategoryKind.Expense, ExpenseClass.Discretionary))).Value;
        Guid delivery;
        await using (var read = db.CreateContext(_family.Id))
        {
            delivery = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao.delivery").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        for (var i = 0; i < 3; i++)
        {
            await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, $"Lanche {i}", 20m, _today, true, _itau, snacks));
        }

        (await scope.HandleAsync<ArchiveCategoryCommand, Result<int>>(new ArchiveCategoryCommand(snacks, _salary))).Error.ShouldBe(CategoryErrors.InvalidMoveTarget, "tipo diferente");
        (await scope.HandleAsync<ArchiveCategoryCommand, Result<int>>(new ArchiveCategoryCommand(snacks, delivery))).Value.ShouldBe(3);
        (await QueryAsync(scope, new GetTransactionsQuery(CategoryId: delivery))).Value.Total.ShouldBe(3);
    }

    [Fact]
    public async Task Concurrent_edit_is_detected_by_row_version()
    {
        Guid id;
        await using (var scope = Owner())
        {
            id = (await Expense(scope, "Mercado", 100m, _today, paid: true)).Value;
        }

        await using var first = db.CreateContext(_family.Id);
        await using var second = db.CreateContext(_family.Id);
        var a = await first.Set<Transaction>().SingleAsync(t => t.Id == id, TestContext.Current.CancellationToken);
        var b = await second.Set<Transaction>().SingleAsync(t => t.Id == id, TestContext.Current.CancellationToken);
        a.UpdateEntry("Mercado A", 110m, _today, null, _itau, _groceries, null, null);
        b.UpdateEntry("Mercado B", 120m, _today, null, _itau, _groceries, null, null);
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Long_lived_scope_sees_changes_made_elsewhere_and_failed_commands_leave_nothing_behind()
    {
        // Simula um circuito Blazor: o mesmo escopo (e DbContext) atende vários comandos ao longo do tempo.
        await using var circuit = Owner();
        var id = (await Expense(circuit, "Mercado", 100m, _today, paid: false)).Value;
        (await circuit.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(id, "Mercado", 110m, _today, _itau, _groceries))).IsSuccess.ShouldBeTrue();

        await using (var other = Owner())
        {
            (await other.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(id, "Mercado do bairro", 120m, _today, _itau, _groceries))).IsSuccess.ShouldBeTrue();
        }

        (await circuit.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(id, "Mercado", 130m, _today, _itau, _groceries))).IsSuccess.ShouldBeTrue("sem dados velhos rastreados no escopo");

        // Comando que falha depois de mexer em memória não pode ter a mudança gravada pelo próximo.
        (await circuit.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(id, "Inválido", 1m, _today, _itau, _salary))).IsFailure.ShouldBeTrue();
        (await circuit.HandleAsync<PayTransactionCommand, Result>(new PayTransactionCommand(id))).IsSuccess.ShouldBeTrue();
        var saved = (await QueryAsync(circuit, new GetTransactionQuery(id))).Value;
        saved.Amount.ShouldBe(130m);
        saved.Description.ShouldBe("Mercado");
    }

    [Fact]
    public async Task Api_creates_pays_and_hides_other_workspaces()
    {
        using var client = Client(_factory);
        await LoginAsync(client, "dono@exemplo.com", Password);
        var ct = TestContext.Current.CancellationToken;
        var baseUrl = $"api/v1/workspaces/{_family.Id}/transactions";

        var created = await client.PostAsJsonAsync(baseUrl, new { type = "Expense", description = "Farmácia", amount = 45.90m, date = _today, status = "Pending", accountId = _itau, categoryId = _groceries, tags = new[] { "saúde" } }, ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<CreatedResponseDto>(ct))!.Id;

        (await client.PostAsync($"{baseUrl}/{id}/pay", JsonContent.Create(new { }), ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var list = await client.GetStringAsync($"{baseUrl}?status=Paid&q=farmacia", ct);
        list.ShouldContain("\"description\":\"Farmácia\"");
        list.ShouldContain("\"status\":\"Paid\"");

        (await client.PostAsJsonAsync($"api/v1/workspaces/{_family.Id}/transfers", new { fromAccountId = _itau, toAccountId = _wallet, amount = 10m, date = _today, status = "Paid" }, ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PostAsJsonAsync($"api/v1/workspaces/{_family.Id}/accounts/{_itau}/balance-adjustments", new { actualBalance = 1000m }, ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        (await client.GetAsync($"api/v1/workspaces/{other.Id}/transactions", ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private sealed record CreatedResponseDto(Guid Id);

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private Task<Result<Guid>> Expense(AsyncServiceScope scope, string description, decimal amount, DateOnly date, bool paid) =>
        scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, description, amount, date, paid, _itau, _groceries));

    private Task<Result<Guid>> Income(AsyncServiceScope scope, string description, decimal amount, DateOnly date, bool paid) =>
        scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Income, description, amount, date, paid, _itau, _salary));

    private async Task<decimal> Balance(AsyncServiceScope scope, string account) =>
        (await QueryAsync(scope, new GetAccountsQuery(IncludeArchived: true))).Value.Accounts.Single(a => a.Name == account).CurrentBalance;

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        // Decoradores são internos: chama pelo método da interface pública.
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

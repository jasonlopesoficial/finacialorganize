using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Reports;
using FinancialApp.Application.Reports.Export;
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

namespace FinancialApp.IntegrationTests.Reports;

/// <summary>T-208 (FIN-076/077): composição que soma 100%, receitas × despesas, filtros, evolução e isolamento.</summary>
public sealed class ReportTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 1, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;
    private Dictionary<string, Guid> _categories = null!;
    private Guid _itau;
    private Guid _nubank;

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
        await using var owner = As(_owner);
        await owner.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 10_000m, new DateOnly(2026, 10, 1)))).Value;
        _nubank = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Nubank", AccountType.Digital, 1000m, new DateOnly(2026, 10, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin076_october_by_category_sums_100_and_filters_apply()
    {
        await Paid(TransactionType.Income, 5000m, new DateOnly(2026, 10, 5), "income.salario.salario", _itau);
        await Paid(TransactionType.Expense, 1800m, new DateOnly(2026, 10, 6), "expense.moradia.aluguel", _itau);
        await Paid(TransactionType.Expense, 600m, new DateOnly(2026, 10, 8), "expense.alimentacao.supermercado", _itau);
        await Paid(TransactionType.Expense, 300m, new DateOnly(2026, 10, 9), "expense.alimentacao.delivery", _nubank);
        await Paid(TransactionType.Expense, 300m, new DateOnly(2026, 11, 9), "expense.alimentacao.delivery", _nubank);
        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 20, 15, 0, 0, TimeSpan.Zero));

        var october = new DateOnly(2026, 10, 1);
        await using var viewer = As(_viewer);
        var byCategory = (await QueryAsync(viewer, new GetReportQuery(ReportKind.ExpensesByCategory, october, october))).Value;
        byCategory.Period.ShouldBe("Outubro de 2026");
        byCategory.Labels.ShouldBe(["Moradia", "Alimentação"]);
        byCategory.Rows[0].Cells[0].Value.ShouldBe(1800m);
        byCategory.Rows[1].Cells[0].Value.ShouldBe(900m, "supermercado e delivery somam na categoria principal");
        byCategory.Rows.Where(r => !r.IsTotal).Sum(r => r.Cells[1].Value!.Value).ShouldBe(100m);
        byCategory.Rows[^1].IsTotal.ShouldBeTrue();

        var drill = (await QueryAsync(viewer, new GetReportQuery(ReportKind.ExpensesByCategory, october, october, CategoryId: _categories["expense.alimentacao"]))).Value;
        drill.Labels.ShouldBe(["Supermercado", "Delivery"], "categoria-mãe no filtro: composição pelas subcategorias");

        var nubankOnly = (await QueryAsync(viewer, new GetReportQuery(ReportKind.IncomeVsExpense, october, new DateOnly(2026, 11, 1), AccountId: _nubank))).Value;
        nubankOnly.Series[1].Values.ShouldBe([300m, 300m]);
        nubankOnly.Series[0].Values.ShouldBe([0m, 0m]);

        var flow = (await QueryAsync(viewer, new GetReportQuery(ReportKind.MonthlyFlow, october, new DateOnly(2026, 11, 1)))).Value;
        flow.Series[0].Values.ShouldBe([2300m, -300m]);
        flow.Series[1].Values.ShouldBe([2300m, 2000m], "acumulado");

        var trend = (await QueryAsync(viewer, new GetReportQuery(ReportKind.SpendingTrend, october, new DateOnly(2026, 11, 1)))).Value;
        trend.Series.Select(s => s.Name).ShouldBe(["Moradia", "Alimentação"]);

        var debts = (await QueryAsync(viewer, new GetReportQuery(ReportKind.Debts))).Value;
        debts.IsEmpty.ShouldBeTrue();

        (await QueryAsync(viewer, new GetReportQuery(ReportKind.IncomeVsExpense, new DateOnly(2026, 11, 1), october))).Error.Type.ShouldBe(ErrorType.Validation);

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id);
        (await QueryAsync(foreign, new GetReportQuery(ReportKind.ExpensesByCategory, october, october))).Value.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public async Task Fin078_viewer_exports_only_this_workspace_and_each_export_is_audited()
    {
        var ct = TestContext.Current.CancellationToken;
        var october = new DateOnly(2026, 10, 1);
        await Paid(TransactionType.Expense, 1800m, new DateOnly(2026, 10, 6), "expense.moradia.aluguel", _itau);
        await Paid(TransactionType.Expense, 300m, new DateOnly(2026, 10, 9), "expense.alimentacao.delivery", _nubank);

        // Outro espaço com um valor inconfundível, que não pode aparecer no arquivo.
        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            await foreign.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
            var account = (await foreign.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Caixa", AccountType.Checking, 0m, october))).Value;
            Guid rent;
            await using (var read = db.CreateContext(other.Id))
            {
                rent = await read.Set<Category>().Where(c => c.SystemKey == "expense.moradia.aluguel").Select(c => c.Id).SingleAsync(ct);
            }

            (await foreign.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "x", 7777m, new DateOnly(2026, 10, 9), true, account, rent))).IsSuccess.ShouldBeTrue();
        }

        await using var viewer = As(_viewer);
        var report = new GetReportQuery(ReportKind.ExpensesByCategory, october, october, AccountId: _itau);
        var csv = (await QueryAsync(viewer, new ExportReportQuery(report, ReportFileFormat.Csv))).Value;
        csv.FileName.ShouldBe("relatorio-despesas-por-categoria-2026-10.csv");
        var text = System.Text.Encoding.UTF8.GetString(csv.Content);
        text.ShouldContain("Filtro;Conta: Itaú");
        text.ShouldContain("Moradia;1800;100");
        text.ShouldNotContain("7777");
        text.ShouldNotContain("Alimentação", customMessage: "o filtro de conta vale no arquivo como na tela");

        (await QueryAsync(viewer, new ExportReportQuery(report, ReportFileFormat.Excel))).Value.ContentType.ShouldBe("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        var pdf = (await QueryAsync(viewer, new ExportReportQuery(report, ReportFileFormat.Pdf))).Value;
        System.Text.Encoding.ASCII.GetString(pdf.Content, 0, 8).ShouldBe("%PDF-1.4");

        await using var audit = db.CreateContext(_family.Id);
        (await audit.AuditLogs.CountAsync(a => a.Action == "reports.exported" && a.ActorUserId == _viewer.Id && a.WorkspaceId == _family.Id, ct)).ShouldBe(3);
    }

    private async Task Paid(TransactionType type, decimal amount, DateOnly date, string category, Guid account)
    {
        _clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero));
        await using var owner = As(_owner);
        (await owner.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(type, "x", amount, date, true, account, _categories[category]))).IsSuccess.ShouldBeTrue();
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

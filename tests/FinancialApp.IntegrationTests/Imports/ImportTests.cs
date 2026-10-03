using System.Text;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Imports;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Categorization;
using FinancialApp.Domain.Engines.Imports;
using FinancialApp.Domain.Imports;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Imports;

public sealed class ImportTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 3, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _viewer = null!;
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
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_viewer.Id, WorkspaceRole.Viewer));
        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 1000m, new DateOnly(2026, 9, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static byte[] Ofx(params (string Date, string Amount, string FitId, string Memo)[] lines)
    {
        var body = string.Concat(lines.Select(l => $"<STMTTRN>\n<TRNTYPE>OTHER\n<DTPOSTED>{l.Date}\n<TRNAMT>{l.Amount}\n<FITID>{l.FitId}\n<MEMO>{l.Memo}\n"));
        return Encoding.UTF8.GetBytes($"OFXHEADER:100\nDATA:OFXSGML\nCHARSET:1252\n\n<OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST>\n{body}</BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>");
    }

    private static readonly byte[] SampleOfx = Ofx(
        ("20260920", "-45.90", "F1", "COMPRA CARTAO - PADARIA SAO JOSE"),
        ("20260921", "-32.50", "F2", "UBER *TRIP"),
        ("20260925", "5000.00", "F3", "SALARIO EMPRESA X"),
        ("20260926", "-89.90", "F4", "IFOOD *RESTAURANTE 1234 SAO PAULO"));

    [Fact]
    public async Task Fin097_preview_without_writing_then_confirm_creates_paid_transactions_in_a_batch()
    {
        await using var scope = Owner();

        var batchId = (await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "extrato.ofx", SampleOfx))).Value;

        var view = (await QueryAsync(scope, new GetImportBatchQuery(batchId))).Value;
        view.Status.ShouldBe(ImportStatus.Reviewing);
        view.Rows.Count.ShouldBe(4);
        Row(view, 2).SuggestedCategoryId.ShouldBe(_categories["expense.transporte.aplicativos_de_transporte"]);
        Row(view, 2).SuggestionSource.ShouldBe(CategorySuggestionSource.Dictionary);
        Row(view, 3).SuggestedCategoryId.ShouldBe(_categories["income.salario.salario"]);
        Row(view, 4).SuggestedCategoryId.ShouldBe(_categories["expense.alimentacao.delivery"]);
        Row(view, 1).SuggestedCategoryId.ShouldBe(_categories["expense.alimentacao.padaria"]);
        (await TransactionsAsync()).ShouldBeEmpty("nada é gravado antes de confirmar");

        var imported = await scope.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(batchId));

        imported.Value.ShouldBe(4);
        var transactions = await TransactionsAsync();
        transactions.Count.ShouldBe(4);
        transactions.ShouldAllBe(t => t.Source == TransactionSource.Import && t.Status == TransactionStatus.Paid && t.ImportBatchId == batchId);
        transactions.Single(t => t.ExternalId == "F3").Type.ShouldBe(TransactionType.Income);
        transactions.Single(t => t.ExternalId == "F1").Amount.Amount.ShouldBe(45.90m);
        (await QueryAsync(scope, new GetAccountsQuery())).Value.Accounts.Single().CurrentBalance.ShouldBe(1000m - 45.90m - 32.50m + 5000m - 89.90m);
        await using var audit = db.CreateContext();
        (await audit.AuditLogs.AnyAsync(a => a.Action == "imports.batch.completed" && a.EntityId == batchId, TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task Fin099_reimporting_the_same_file_marks_every_row_as_duplicate_and_unchecked()
    {
        await using var scope = Owner();
        await scope.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand((await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "extrato.ofx", SampleOfx))).Value));

        var again = (await QueryAsync(scope, new GetImportBatchQuery((await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "extrato.ofx", SampleOfx))).Value))).Value;

        again.SameFileImportedBefore.ShouldBeTrue();
        again.Rows.ShouldAllBe(r => r.Duplicate == DuplicateKind.SameExternalId && r.Decision == ImportDecision.Skip);
        again.ToImport.ShouldBe(0);
    }

    [Fact]
    public async Task Probable_duplicate_against_manual_entry_within_two_days()
    {
        await using var scope = Owner();
        await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Padaria São José", 45.90m, new DateOnly(2026, 9, 21), true, _itau, _categories["expense.alimentacao.padaria"]));

        var view = (await QueryAsync(scope, new GetImportBatchQuery((await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "extrato.ofx", SampleOfx))).Value))).Value;

        Row(view, 1).Duplicate.ShouldBe(DuplicateKind.Probable);
        Row(view, 1).Decision.ShouldBe(ImportDecision.Skip);
        Row(view, 2).Duplicate.ShouldBe(DuplicateKind.None);
    }

    [Fact]
    public async Task Fin098_brazilian_csv_with_column_mapping()
    {
        await using var scope = Owner();
        var csv = Encoding.GetEncoding(1252).GetBytes("Data;Histórico;Valor\r\n22/09/2026;Compra Mercado Bom Preço;-1.234,56\r\n23/09/2026;Linha ruim;xx\r\n");

        var batchId = (await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "extrato.csv", csv))).Value;
        var mapping = (await QueryAsync(scope, new GetImportBatchQuery(batchId))).Value;
        mapping.Status.ShouldBe(ImportStatus.Mapping);
        mapping.Headers.ShouldBe(["Data", "Histórico", "Valor"]);
        mapping.SuggestedMapping.ShouldBe(new CsvMapping(0, 1, 2));
        (await scope.HandleAsync<MapCsvColumnsCommand, Result>(new MapCsvColumnsCommand(batchId, new CsvMapping(0, 0, 2)))).Error.ShouldBe(ImportErrors.InvalidMapping);

        (await scope.HandleAsync<MapCsvColumnsCommand, Result>(new MapCsvColumnsCommand(batchId, mapping.SuggestedMapping!))).IsSuccess.ShouldBeTrue();

        var view = (await QueryAsync(scope, new GetImportBatchQuery(batchId))).Value;
        Row(view, 1).Amount.ShouldBe(-1234.56m);
        Row(view, 1).SuggestedCategoryId.ShouldBe(_categories["expense.alimentacao.supermercado"]);
        Row(view, 2).IsValid.ShouldBeFalse();
        Row(view, 2).Decision.ShouldBe(ImportDecision.Skip);
        (await scope.HandleAsync<DecideImportRowCommand, Result>(new DecideImportRowCommand(batchId, 2, ImportDecision.Import, null))).Error.ShouldBe(ImportErrors.RowHasIssues);
        (await scope.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(batchId))).Value.ShouldBe(1);
    }

    [Fact]
    public async Task Fin100_correction_creates_rule_used_by_next_imports()
    {
        await using var scope = Owner();
        var first = (await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "a.ofx", Ofx(("20260920", "-12.00", "A1", "BAR DO ZE"), ("20260921", "-15.00", "A2", "BAR DO ZE"))))).Value;
        var view = (await QueryAsync(scope, new GetImportBatchQuery(first))).Value;
        Row(view, 1).SuggestionSource.ShouldBe(CategorySuggestionSource.None);
        (await scope.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(first))).Error.ShouldBe(ImportErrors.MissingCategory);

        await scope.HandleAsync<DecideImportRowCommand, Result>(new DecideImportRowCommand(first, 1, ImportDecision.Import, _categories["expense.lazer.bares"], CreateRule: true));

        view = (await QueryAsync(scope, new GetImportBatchQuery(first))).Value;
        Row(view, 2).CategoryId.ShouldBe(_categories["expense.lazer.bares"], "a regra já vale para as outras linhas do mesmo comerciante");
        await scope.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(first));

        var second = (await QueryAsync(scope, new GetImportBatchQuery((await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "b.ofx", Ofx(("20260928", "-20.00", "B1", "BAR DO ZE 22/09"))))).Value))).Value;
        Row(second, 1).SuggestionSource.ShouldBe(CategorySuggestionSource.Rule);
        Row(second, 1).CategoryId.ShouldBe(_categories["expense.lazer.bares"]);
        var rules = (await QueryAsync(scope, new GetCategorizationRulesQuery())).Value;
        rules.Single().Pattern.ShouldBe("BAR DO ZE");
        rules.Single().HitCount.ShouldBe(2, "as duas linhas do primeiro lote foram importadas com a categoria da regra");
    }

    [Fact]
    public async Task Undo_within_seven_days_keeps_edited_transactions_and_expires_after()
    {
        await using var scope = Owner();
        var batchId = (await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "extrato.ofx", SampleOfx))).Value;
        await scope.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(batchId));
        _clock.Advance(TimeSpan.FromDays(1));
        var edited = (await TransactionsAsync()).Single(t => t.ExternalId == "F2").Id;
        await scope.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(edited, "Uber para o trabalho", 32.50m, new DateOnly(2026, 9, 21), _itau, _categories["expense.transporte.aplicativos_de_transporte"]));

        (await scope.HandleAsync<UndoImportCommand, Result<int>>(new UndoImportCommand(batchId))).Value.ShouldBe(3);

        (await TransactionsAsync()).Select(t => t.Id).ShouldBe([edited]);
        (await QueryAsync(scope, new GetImportBatchQuery(batchId))).Value.Status.ShouldBe(ImportStatus.Undone);

        var other = (await scope.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "c.ofx", Ofx(("20260929", "-10.00", "C1", "PADARIA"))))).Value;
        await scope.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(other));
        _clock.Advance(TimeSpan.FromDays(8));
        (await scope.HandleAsync<UndoImportCommand, Result<int>>(new UndoImportCommand(other))).Error.ShouldBe(ImportErrors.UndoExpired);
    }

    [Fact]
    public async Task Limits_roles_and_isolation()
    {
        await using (var owner = Owner())
        {
            (await owner.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "grande.csv", new byte[ImportBatch.MaxFileBytes + 1]))).Error.ShouldBe(ImportErrors.TooLarge);
        }

        Guid batchId;
        await using (var owner = Owner())
        {
            batchId = (await owner.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "extrato.ofx", SampleOfx))).Value;
        }

        await using (var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id))
        {
            (await viewer.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "x.ofx", SampleOfx))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await viewer.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(batchId))).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id);
        (await QueryAsync(foreign, new GetImportBatchQuery(batchId))).Error.ShouldBe(ImportErrors.NotFound);
        (await foreign.HandleAsync<ConfirmImportCommand, Result<int>>(new ConfirmImportCommand(batchId))).Error.ShouldBe(ImportErrors.NotFound);
        (await foreign.HandleAsync<UploadStatementCommand, Result<Guid>>(new UploadStatementCommand(_itau, "x.ofx", SampleOfx))).Error.ShouldBe(TransactionErrors.AccountNotFound);
        (await QueryAsync(foreign, new GetImportsQuery())).Value.ShouldBeEmpty();
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private static ImportRowView Row(ImportBatchView view, int number) => view.Rows.Single(r => r.RowNumber == number);

    private async Task<List<Transaction>> TransactionsAsync()
    {
        await using var read = db.CreateContext(_family.Id);
        return await read.Set<Transaction>().Where(t => t.Source != TransactionSource.System).ToListAsync(TestContext.Current.CancellationToken);
    }

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

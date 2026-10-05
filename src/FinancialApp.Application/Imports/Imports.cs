using System.Security.Cryptography;
using System.Text.Json;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Categorization;
using FinancialApp.Domain.Engines.Imports;
using FinancialApp.Domain.Imports;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Imports;

// ---------- Leitura ----------

public sealed record ImportRowView(
    int RowNumber,
    DateOnly? Date,
    decimal? Amount,
    string Description,
    string Merchant,
    IReadOnlyList<string> Issues,
    Guid? SuggestedCategoryId,
    CategorySuggestionSource SuggestionSource,
    string SuggestionReason,
    Guid? CategoryId,
    DuplicateKind Duplicate,
    ImportDecision Decision,
    bool IsValid);

public sealed record ImportBatchView(
    Guid Id,
    Guid AccountId,
    string AccountName,
    string FileName,
    ImportFormat Format,
    ImportStatus Status,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> SampleCells,
    CsvMapping? SuggestedMapping,
    IReadOnlyList<ImportRowView> Rows,
    int ToImport,
    int Duplicates,
    int WithIssues,
    bool SameFileImportedBefore,
    int ImportedRows,
    DateTimeOffset? UndoUntil,
    bool CanUndo);

public sealed record ImportSummary(Guid Id, string FileName, string AccountName, ImportStatus Status, int ImportedRows, DateTimeOffset CreatedAt, DateTimeOffset? UndoUntil, bool CanUndo);

public sealed record CategorizationRuleView(Guid Id, RuleMatchType MatchType, string Pattern, Guid CategoryId, string CategoryName, bool IsExpense, int HitCount);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetImportBatchQuery(Guid BatchId) : IQuery<Result<ImportBatchView>>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetImportsQuery : IQuery<Result<IReadOnlyList<ImportSummary>>>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetCategorizationRulesQuery : IQuery<Result<IReadOnlyList<CategorizationRuleView>>>;

// ---------- Escrita ----------

/// <summary>FIN-097/098: lê o arquivo e abre o lote. Nada vira lançamento até a confirmação (BR-IMP-003).</summary>
[RequiresPermission(Permission.ImportsRun)]
public sealed record UploadStatementCommand(Guid AccountId, string FileName, byte[] Content, string? Sheet = null) : ICommand<Result<Guid>>;

/// <summary>FIN-101: abas de uma planilha XLSX, para a pessoa escolher antes de enviar (o arquivo não é guardado).</summary>
[RequiresPermission(Permission.ImportsRun)]
public sealed record GetWorkbookSheetsQuery(string FileName, byte[] Content) : IQuery<Result<IReadOnlyList<string>>>;

[RequiresPermission(Permission.ImportsRun)]
public sealed record MapCsvColumnsCommand(Guid BatchId, CsvMapping Mapping) : ICommand<Result>;

/// <summary>Marca ou desmarca a linha e escolhe a categoria. <c>CreateRule</c>: "sempre categorizar este comerciante assim" (BR-IMP-008).</summary>
[RequiresPermission(Permission.ImportsRun)]
public sealed record DecideImportRowCommand(Guid BatchId, int RowNumber, ImportDecision Decision, Guid? CategoryId, bool CreateRule = false) : ICommand<Result>;

[RequiresPermission(Permission.ImportsRun)]
public sealed record ConfirmImportCommand(Guid BatchId) : ICommand<Result<int>>;

/// <summary>BR-IMP-006: em até 7 dias, remove os lançamentos do lote que não foram alterados depois. Retorna quantos saíram.</summary>
[RequiresPermission(Permission.ImportsRun)]
public sealed record UndoImportCommand(Guid BatchId) : ICommand<Result<int>>;

[RequiresPermission(Permission.ImportsRun)]
public sealed record CancelImportCommand(Guid BatchId) : ICommand<Result>;

[RequiresPermission(Permission.CategoriesManage)]
public sealed record DeleteCategorizationRuleCommand(Guid RuleId) : ICommand<Result>;

internal sealed record CsvData(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Cells, CsvMapping? Suggested);

/// <summary>Monta as linhas do lote: sugestão de categoria e duplicados contra os lançamentos da conta e do próprio arquivo.</summary>
public sealed class ImportRowBuilder(IAppDbContext db, ITenantContext tenant, WorkspaceClock workspaceClock)
{
    public async Task<IReadOnlyList<ImportRow>> BuildAsync(Guid accountId, IReadOnlyList<StatementLine> lines, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var context = await CategorizationContextAsync(today, cancellationToken);

        var dates = lines.Where(l => l.Date is not null).Select(l => l.Date!.Value).ToList();
        var existing = new List<ExistingEntry>();
        if (dates.Count > 0)
        {
            var from = dates.Min().AddDays(-DuplicateDetector.DateToleranceDays);
            var to = dates.Max().AddDays(DuplicateDetector.DateToleranceDays);
            var externalIds = lines.Where(l => l.ExternalId is not null).Select(l => l.ExternalId!).ToList();
            var candidates = await db.Set<Transaction>().AsNoTracking()
                .Where(t => t.AccountId == accountId && t.Status != TransactionStatus.Canceled
                    && ((t.Date >= from && t.Date <= to) || (t.ExternalId != null && externalIds.Contains(t.ExternalId))))
                .Select(t => new { t.Id, t.Date, Amount = t.Amount.Amount, t.Type, t.TransferDirection, t.Description, t.ExternalId })
                .ToListAsync(cancellationToken);
            existing.AddRange(candidates.Select(t => new ExistingEntry(
                t.Id,
                t.Date,
                t.Type == TransactionType.Income || t.TransferDirection == TransferDirection.In ? t.Amount : -t.Amount,
                MerchantNormalizer.Normalize(t.Description),
                t.ExternalId)));
        }

        var rows = new List<ImportRow>(lines.Count);
        var seenExternal = new HashSet<string>();
        foreach (var line in lines)
        {
            var issues = line.Issues.ToList();
            if (line.Date > today)
            {
                issues.Add("Data no futuro.");
            }

            var merchant = MerchantNormalizer.Normalize(line.Description);
            var isExpense = line.Amount < 0m;
            var suggestion = line.Amount is null or 0m
                ? new CategorySuggestion(null, CategorySuggestionSource.None, 0m, "Sem valor.")
                : CategorizationEngine.Suggest(merchant, isExpense, context.Rules, context.History, context.Dictionary);

            var duplicate = line.ExternalId is not null && !seenExternal.Add(line.ExternalId)
                ? new DuplicateMatch(DuplicateKind.SameExternalId, null)
                : line.Date is { } date && line.Amount is { } amount
                    ? DuplicateDetector.Find(date, amount, merchant, line.ExternalId, existing)
                    : new DuplicateMatch(DuplicateKind.None, null);
            rows.Add(new ImportRow(tenant.WorkspaceId, line.RowNumber, line.Date, line.Amount, line.Description, line.ExternalId, issues, suggestion, duplicate));
        }

        return rows;
    }

    public async Task<(IReadOnlyList<CategorizationRuleInput> Rules, IReadOnlyList<CategorizedHistory> History, IReadOnlyList<DictionaryEntry> Dictionary)> CategorizationContextAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var rules = await db.Set<CategorizationRule>().AsNoTracking()
            .Join(db.Set<Category>().Where(c => !c.Archived), r => r.CategoryId, c => c.Id, (r, c) => r)
            .ToListAsync(cancellationToken);
        var since = today.AddMonths(-12);
        var history = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.CategoryId != null && t.Date >= since && t.Source != TransactionSource.System && t.Status != TransactionStatus.Canceled
                && (t.Type == TransactionType.Income || t.Type == TransactionType.Expense))
            .OrderByDescending(t => t.Date)
            .Take(5000)
            .Select(t => new { t.Description, CategoryId = t.CategoryId!.Value, t.Type })
            .ToListAsync(cancellationToken);
        var keys = await db.Set<Category>().AsNoTracking().Where(c => c.SystemKey != null && !c.Archived)
            .ToDictionaryAsync(c => c.SystemKey!, c => c.Id, cancellationToken);

        return (
            [.. rules.Select(r => new CategorizationRuleInput(r.Id, r.MatchType, r.Pattern, r.CategoryId, r.IsExpense, $"criada em {r.CreatedAt.ToOffset(TimeSpan.FromHours(-3)):dd/MM/yyyy}"))],
            [.. history.Select(h => new CategorizedHistory(MerchantNormalizer.Normalize(h.Description), h.CategoryId, h.Type == TransactionType.Expense))],
            [.. MerchantDictionary.Entries.Where(e => keys.ContainsKey(e.CategoryKey)).Select(e => new DictionaryEntry(e.Pattern, keys[e.CategoryKey], e.CategoryKey.StartsWith("expense.", StringComparison.Ordinal)))]);
    }
}

public sealed class WorkbookSheetsHandler(IStatementReader reader) : IQueryHandler<GetWorkbookSheetsQuery, Result<IReadOnlyList<string>>>
{
    public Task<Result<IReadOnlyList<string>>> Handle(GetWorkbookSheetsQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<Result<IReadOnlyList<string>>>(query.Content is null || query.Content.Length > ImportBatch.MaxFileBytes
            ? ImportErrors.TooLarge
            : Result.Success(reader.Sheets(query.Content, query.FileName ?? string.Empty)));
}

public sealed class ImportCommandHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    IAuditService audit,
    TimeProvider clock,
    IStatementReader reader,
    ImportRowBuilder builder,
    TransactionSupport support)
    : ICommandHandler<UploadStatementCommand, Result<Guid>>,
      ICommandHandler<MapCsvColumnsCommand, Result>,
      ICommandHandler<DecideImportRowCommand, Result>,
      ICommandHandler<ConfirmImportCommand, Result<int>>,
      ICommandHandler<UndoImportCommand, Result<int>>,
      ICommandHandler<CancelImportCommand, Result>,
      ICommandHandler<DeleteCategorizationRuleCommand, Result>
{
    private const string Entity = nameof(ImportBatch);

    public async Task<Result<Guid>> Handle(UploadStatementCommand command, CancellationToken cancellationToken)
    {
        if (command.Content is null || command.Content.Length == 0)
        {
            return ImportErrors.NoRows;
        }

        if (command.Content.Length > ImportBatch.MaxFileBytes)
        {
            return ImportErrors.TooLarge;
        }

        var account = await support.EnsureAccountAsync(command.AccountId, cancellationToken);
        if (account.IsFailure)
        {
            return account.Error;
        }

        var read = reader.Read(command.Content, command.FileName ?? string.Empty, command.Sheet);
        if (read.IsFailure)
        {
            return read.Error;
        }

        var statement = read.Value;
        var count = statement.Format == StatementFormat.Ofx ? statement.Lines.Count : statement.Cells.Count;
        if (count > ImportBatch.MaxRows)
        {
            return ImportErrors.TooManyRows;
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(command.Content));
        var csv = statement.Format == StatementFormat.Csv
            ? JsonSerializer.Serialize(new CsvData(statement.Headers, statement.Cells, statement.SuggestedMapping))
            : null;
        var batch = ImportBatch.Start(tenant.WorkspaceId, command.AccountId, command.FileName ?? "extrato", statement.Format == StatementFormat.Ofx ? ImportFormat.Ofx : ImportFormat.Csv, sha, csv);
        if (statement.Format == StatementFormat.Ofx)
        {
            var rows = await builder.BuildAsync(command.AccountId, statement.Lines, cancellationToken);
            var set = batch.SetRows(rows, null);
            if (set.IsFailure)
            {
                return set.Error;
            }
        }

        db.Set<ImportBatch>().Add(batch);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("imports.batch.uploaded", Entity, batch.Id, new Dictionary<string, string> { ["format"] = batch.Format.ToString(), ["rows"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture) }), cancellationToken);
        return batch.Id;
    }

    public async Task<Result> Handle(MapCsvColumnsCommand command, CancellationToken cancellationToken)
    {
        var batch = await LoadAsync(command.BatchId, cancellationToken);
        if (batch is null)
        {
            return ImportErrors.NotFound;
        }

        if (batch.Format != ImportFormat.Csv || batch.CsvData is null || batch.Status is not (ImportStatus.Mapping or ImportStatus.Reviewing))
        {
            return ImportErrors.NotEditable;
        }

        var data = JsonSerializer.Deserialize<CsvData>(batch.CsvData)!;
        var m = command.Mapping;
        int[] columns = [m.DateColumn, m.DescriptionColumn, m.AmountColumn];
        if (columns.Distinct().Count() != 3 || columns.Any(c => c < 0 || c >= data.Headers.Count))
        {
            return ImportErrors.InvalidMapping;
        }

        var lines = StatementValues.MapCsv(data.Cells, m);
        var rows = await builder.BuildAsync(batch.AccountId, lines, cancellationToken);
        var set = batch.SetRows(rows, JsonSerializer.Serialize(m));
        if (set.IsFailure)
        {
            return set;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(DecideImportRowCommand command, CancellationToken cancellationToken)
    {
        var batch = await LoadAsync(command.BatchId, cancellationToken);
        if (batch is null)
        {
            return ImportErrors.NotFound;
        }

        var row = batch.Rows.SingleOrDefault(r => r.RowNumber == command.RowNumber);
        if (row is null)
        {
            return ImportErrors.RowNotFound;
        }

        if (command.CategoryId is { } categoryId)
        {
            var category = await support.EnsureCategoryAsync(categoryId, row.IsExpense ? TransactionType.Expense : TransactionType.Income, cancellationToken);
            if (category.IsFailure)
            {
                return category;
            }
        }

        var decided = batch.Decide(command.RowNumber, command.Decision, command.CategoryId);
        if (decided.IsFailure)
        {
            return decided;
        }

        if (command.CreateRule && command.CategoryId is { } ruleCategory && row.Merchant.Length >= 2)
        {
            var rule = await db.Set<CategorizationRule>()
                .SingleOrDefaultAsync(r => r.MatchType == RuleMatchType.Equals && r.Pattern == row.Merchant && r.IsExpense == row.IsExpense, cancellationToken);
            if (rule is null)
            {
                var created = CategorizationRule.Create(tenant.WorkspaceId, RuleMatchType.Equals, row.Merchant, ruleCategory, row.IsExpense);
                if (created.IsFailure)
                {
                    return created.Error;
                }

                db.Set<CategorizationRule>().Add(created.Value);
            }
            else
            {
                rule.ChangeCategory(ruleCategory);
            }

            // A regra vale já para as outras linhas do mesmo comerciante que ainda estão com a sugestão automática.
            foreach (var other in batch.Rows.Where(r => r.RowNumber != row.RowNumber && r.Merchant == row.Merchant && r.IsExpense == row.IsExpense && r.CategoryId == r.SuggestedCategoryId))
            {
                batch.Decide(other.RowNumber, other.Decision, ruleCategory);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        if (command.CreateRule)
        {
            await audit.RecordAsync(new AuditEntry("imports.rule.saved", nameof(CategorizationRule), null, new Dictionary<string, string> { ["pattern"] = row.Merchant }), cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result<int>> Handle(ConfirmImportCommand command, CancellationToken cancellationToken)
    {
        var batch = await LoadAsync(command.BatchId, cancellationToken);
        if (batch is null)
        {
            return ImportErrors.NotFound;
        }

        if (batch.Status != ImportStatus.Reviewing)
        {
            return ImportErrors.NotEditable;
        }

        var rows = batch.GetRowsToImport().ToList();
        if (rows.Count == 0)
        {
            return ImportErrors.NothingToImport;
        }

        if (rows.Any(r => r.CategoryId is null))
        {
            return ImportErrors.MissingCategory;
        }

        var account = await support.EnsureAccountAsync(batch.AccountId, cancellationToken);
        if (account.IsFailure)
        {
            return account.Error;
        }

        var responsible = await support.MyMemberIdAsync(cancellationToken);
        var created = new Dictionary<int, Guid>();
        foreach (var row in rows)
        {
            var transaction = Transaction.CreateImported(
                tenant.WorkspaceId,
                row.IsExpense ? TransactionType.Expense : TransactionType.Income,
                row.Description.Length == 0 ? "Lançamento importado" : row.Description,
                Math.Abs(row.Amount!.Value),
                row.Date!.Value,
                batch.AccountId,
                row.CategoryId!.Value,
                responsible,
                batch.Id,
                row.ExternalId);
            if (transaction.IsFailure)
            {
                return Error.Validation(transaction.Error.Code, $"Linha {row.RowNumber}: {transaction.Error.Message}");
            }

            db.Set<Transaction>().Add(transaction.Value);
            created[row.RowNumber] = transaction.Value.Id;
        }

        var now = clock.GetUtcNow();
        // Uso das regras: cada linha importada na categoria de uma regra que casa com o comerciante.
        foreach (var rule in await db.Set<CategorizationRule>().ToListAsync(cancellationToken))
        {
            foreach (var _ in rows.Where(r => r.IsExpense == rule.IsExpense && r.CategoryId == rule.CategoryId && CategorizationEngine.Matches(r.Merchant, rule.MatchType, rule.Pattern)))
            {
                rule.Hit(now);
            }
        }

        var completed = batch.Complete(created, now);
        if (completed.IsFailure)
        {
            return completed.Error;
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await audit.RecordAsync(new AuditEntry("imports.batch.completed", Entity, batch.Id, new Dictionary<string, string> { ["imported"] = created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }), cancellationToken);
        return created.Count;
    }

    public async Task<Result<int>> Handle(UndoImportCommand command, CancellationToken cancellationToken)
    {
        var batch = await LoadAsync(command.BatchId, cancellationToken);
        if (batch is null)
        {
            return ImportErrors.NotFound;
        }

        var now = clock.GetUtcNow();
        var completedAt = batch.CompletedAt;
        var undone = batch.Undo(now);
        if (undone.IsFailure)
        {
            return undone.Error;
        }

        // Só sai o que não foi alterado depois da importação (a pessoa pode ter editado ou recategorizado).
        var transactions = await db.Set<Transaction>().Where(t => t.ImportBatchId == batch.Id).ToListAsync(cancellationToken);
        var removable = transactions.Where(t => t.UpdatedAt is null || t.UpdatedAt <= completedAt!.Value.AddSeconds(5)).ToList();
        foreach (var transaction in removable)
        {
            transaction.MarkDeleted(now);
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await audit.RecordAsync(new AuditEntry("imports.batch.undone", Entity, batch.Id, new Dictionary<string, string> { ["removed"] = removable.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ["kept"] = (transactions.Count - removable.Count).ToString(System.Globalization.CultureInfo.InvariantCulture) }), cancellationToken);
        return removable.Count;
    }

    public async Task<Result> Handle(CancelImportCommand command, CancellationToken cancellationToken)
    {
        var batch = await LoadAsync(command.BatchId, cancellationToken);
        if (batch is null)
        {
            return ImportErrors.NotFound;
        }

        var canceled = batch.Cancel();
        if (canceled.IsFailure)
        {
            return canceled;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(DeleteCategorizationRuleCommand command, CancellationToken cancellationToken)
    {
        var rule = await db.Set<CategorizationRule>().SingleOrDefaultAsync(r => r.Id == command.RuleId, cancellationToken);
        if (rule is null)
        {
            return ImportErrors.RuleNotFound;
        }

        db.Set<CategorizationRule>().Remove(rule);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("imports.rule.deleted", nameof(CategorizationRule), rule.Id), cancellationToken);
        return Result.Success();
    }

    private Task<ImportBatch?> LoadAsync(Guid id, CancellationToken cancellationToken) =>
        db.Set<ImportBatch>().Include(b => b.Rows).SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
}

public sealed class ImportQueryHandlers(IAppDbContext db, TimeProvider clock)
    : IQueryHandler<GetImportBatchQuery, Result<ImportBatchView>>,
      IQueryHandler<GetImportsQuery, Result<IReadOnlyList<ImportSummary>>>,
      IQueryHandler<GetCategorizationRulesQuery, Result<IReadOnlyList<CategorizationRuleView>>>
{
    public async Task<Result<ImportBatchView>> Handle(GetImportBatchQuery query, CancellationToken cancellationToken)
    {
        var batch = await db.Set<ImportBatch>().AsNoTracking().Include(b => b.Rows).SingleOrDefaultAsync(b => b.Id == query.BatchId, cancellationToken);
        if (batch is null)
        {
            return ImportErrors.NotFound;
        }

        var accountName = await db.Set<Account>().Where(a => a.Id == batch.AccountId).Select(a => a.Name).SingleOrDefaultAsync(cancellationToken) ?? string.Empty;
        var csv = batch.CsvData is null ? null : JsonSerializer.Deserialize<CsvData>(batch.CsvData);
        var sameFile = await db.Set<ImportBatch>().AnyAsync(b => b.Id != batch.Id && b.AccountId == batch.AccountId && b.FileSha256 == batch.FileSha256 && b.Status == ImportStatus.Completed, cancellationToken);
        var rows = batch.Rows.OrderBy(r => r.RowNumber).ToList();
        return new ImportBatchView(
            batch.Id,
            batch.AccountId,
            accountName,
            batch.FileName,
            batch.Format,
            batch.Status,
            csv?.Headers ?? [],
            csv is null ? [] : [.. csv.Cells.Take(5)],
            csv?.Suggested,
            [.. rows.Select(r => new ImportRowView(r.RowNumber, r.Date, r.Amount, r.Description, r.Merchant, r.Issues, r.SuggestedCategoryId, r.SuggestionSource, r.SuggestionReason, r.CategoryId, r.Duplicate, r.Decision, r.IsValid))],
            rows.Count(r => r.Decision == ImportDecision.Import),
            rows.Count(r => r.Duplicate != DuplicateKind.None),
            rows.Count(r => !r.IsValid),
            sameFile,
            batch.ImportedRows,
            batch.UndoUntil,
            batch.CanUndo(clock.GetUtcNow()));
    }

    public async Task<Result<IReadOnlyList<ImportSummary>>> Handle(GetImportsQuery query, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var batches = await db.Set<ImportBatch>().AsNoTracking()
            .Where(b => b.Status != ImportStatus.Canceled)
            .OrderByDescending(b => b.CreatedAt)
            .Take(20)
            .Join(db.Set<Account>(), b => b.AccountId, a => a.Id, (b, a) => new { Batch = b, a.Name })
            .ToListAsync(cancellationToken);
        return batches.Select(x => new ImportSummary(x.Batch.Id, x.Batch.FileName, x.Name, x.Batch.Status, x.Batch.ImportedRows, x.Batch.CreatedAt, x.Batch.UndoUntil, x.Batch.CanUndo(now))).ToList();
    }

    public async Task<Result<IReadOnlyList<CategorizationRuleView>>> Handle(GetCategorizationRulesQuery query, CancellationToken cancellationToken)
    {
        var rules = await db.Set<CategorizationRule>().AsNoTracking()
            .Join(db.Set<Category>(), r => r.CategoryId, c => c.Id, (r, c) => new { Rule = r, c.Name })
            .OrderBy(x => x.Rule.Pattern)
            .ToListAsync(cancellationToken);
        return rules.Select(x => new CategorizationRuleView(x.Rule.Id, x.Rule.MatchType, x.Rule.Pattern, x.Rule.CategoryId, x.Name, x.Rule.IsExpense, x.Rule.HitCount)).ToList();
    }
}

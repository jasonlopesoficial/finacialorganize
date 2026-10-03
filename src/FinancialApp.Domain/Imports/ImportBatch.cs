using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Categorization;
using FinancialApp.Domain.Engines.Imports;

namespace FinancialApp.Domain.Imports;

public enum ImportFormat
{
    Ofx,
    Csv,
}

public enum ImportStatus
{
    Mapping,
    Reviewing,
    Completed,
    Canceled,
    Undone,
}

public enum ImportDecision
{
    Import,
    Skip,
}

/// <summary>
/// Lote de importação (docs/09 <c>integrations.import_batches</c>, BR-IMP-001..006): nada vira lançamento antes da
/// confirmação; duplicados e linhas com problema começam desmarcados; confirmado, pode ser desfeito em até 7 dias.
/// O arquivo não é guardado: só as linhas interpretadas (e as células cruas do CSV até o mapeamento).
/// </summary>
public sealed class ImportBatch : AggregateRoot, IWorkspaceOwned, IAuditable
{
    public const int MaxRows = 5000;
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public const int FileNameMaxLength = 200;
    public static readonly TimeSpan UndoWindow = TimeSpan.FromDays(7);

    private readonly List<ImportRow> _rows = [];

    private ImportBatch()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid AccountId { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public ImportFormat Format { get; private set; }

    public string FileSha256 { get; private set; } = string.Empty;

    public ImportStatus Status { get; private set; }

    /// <summary>Cabeçalho e células do CSV (JSON) até o mapeamento; apagado depois.</summary>
    public string? CsvData { get; private set; }

    public string? ColumnMapping { get; private set; }

    public int ImportedRows { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? UndoUntil { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public IReadOnlyList<ImportRow> Rows => _rows.AsReadOnly();

    public static ImportBatch Start(Guid workspaceId, Guid accountId, string fileName, ImportFormat format, string sha256, string? csvData)
    {
        var name = Path.GetFileName(fileName ?? string.Empty).Trim();
        return new ImportBatch
        {
            WorkspaceId = Guard.NotEmpty(workspaceId),
            AccountId = Guard.NotEmpty(accountId),
            FileName = name.Length > FileNameMaxLength ? name[..FileNameMaxLength] : name,
            Format = format,
            FileSha256 = sha256,
            CsvData = csvData,
            Status = format == ImportFormat.Csv ? ImportStatus.Mapping : ImportStatus.Reviewing,
        };
    }

    /// <summary>Linhas interpretadas com sugestão de categoria e duplicado. Duplicados e linhas com problema começam como "pular".</summary>
    public Result SetRows(IEnumerable<ImportRow> rows, string? columnMapping)
    {
        if (Status is not (ImportStatus.Mapping or ImportStatus.Reviewing))
        {
            return ImportErrors.NotEditable;
        }

        _rows.Clear();
        _rows.AddRange(rows);
        if (_rows.Count == 0)
        {
            return ImportErrors.NoRows;
        }

        ColumnMapping = columnMapping;
        Status = ImportStatus.Reviewing;
        return Result.Success();
    }

    public Result Decide(int rowNumber, ImportDecision decision, Guid? categoryId)
    {
        if (Status != ImportStatus.Reviewing)
        {
            return ImportErrors.NotEditable;
        }

        var row = _rows.SingleOrDefault(r => r.RowNumber == rowNumber);
        if (row is null)
        {
            return ImportErrors.RowNotFound;
        }

        if (decision == ImportDecision.Import && !row.IsValid)
        {
            return ImportErrors.RowHasIssues;
        }

        row.Decide(decision, categoryId);
        return Result.Success();
    }

    public IReadOnlyList<ImportRow> GetRowsToImport() => [.. _rows.Where(r => r.Decision == ImportDecision.Import)];

    public Result Complete(IReadOnlyDictionary<int, Guid> createdTransactions, DateTimeOffset now)
    {
        if (Status != ImportStatus.Reviewing)
        {
            return ImportErrors.NotEditable;
        }

        foreach (var row in _rows)
        {
            row.Link(createdTransactions.TryGetValue(row.RowNumber, out var id) ? id : null);
        }

        ImportedRows = createdTransactions.Count;
        Status = ImportStatus.Completed;
        CompletedAt = now;
        UndoUntil = now + UndoWindow;
        CsvData = null;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (ImportStatus.Mapping or ImportStatus.Reviewing))
        {
            return ImportErrors.NotEditable;
        }

        Status = ImportStatus.Canceled;
        CsvData = null;
        return Result.Success();
    }

    public bool CanUndo(DateTimeOffset now) => Status == ImportStatus.Completed && UndoUntil > now;

    public Result Undo(DateTimeOffset now)
    {
        if (!CanUndo(now))
        {
            return ImportErrors.UndoExpired;
        }

        Status = ImportStatus.Undone;
        return Result.Success();
    }
}

/// <summary>Linha do extrato no lote (docs/09 <c>import_rows</c>).</summary>
public sealed class ImportRow : Entity, IWorkspaceOwned
{
    public const int DescriptionMaxLength = 200;

    private ImportRow()
    {
    }

    public ImportRow(
        Guid workspaceId,
        int rowNumber,
        DateOnly? date,
        decimal? amount,
        string description,
        string? externalId,
        IReadOnlyList<string> issues,
        CategorySuggestion suggestion,
        DuplicateMatch duplicate)
    {
        WorkspaceId = Guard.NotEmpty(workspaceId);
        RowNumber = rowNumber;
        Date = date;
        Amount = amount;
        var text = TextNormalizer.CollapseSpaces(description);
        Description = text.Length > DescriptionMaxLength ? text[..DescriptionMaxLength] : text;
        Merchant = MerchantNormalizer.Normalize(Description);
        ExternalId = string.IsNullOrWhiteSpace(externalId) ? null : externalId.Trim();
        Issues = [.. issues];
        SuggestedCategoryId = suggestion.CategoryId;
        SuggestionSource = suggestion.Source;
        SuggestionReason = suggestion.Reason;
        CategoryId = suggestion.CategoryId;
        Duplicate = duplicate.Kind;
        DuplicateOfTransactionId = duplicate.TransactionId;
        Decision = IsValid && duplicate.Kind == DuplicateKind.None ? ImportDecision.Import : ImportDecision.Skip;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid BatchId { get; private set; }

    public int RowNumber { get; private set; }

    public DateOnly? Date { get; private set; }

    public decimal? Amount { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public string Merchant { get; private set; } = string.Empty;

    public string? ExternalId { get; private set; }

    public List<string> Issues { get; private set; } = [];

    public Guid? SuggestedCategoryId { get; private set; }

    public CategorySuggestionSource SuggestionSource { get; private set; }

    public string SuggestionReason { get; private set; } = string.Empty;

    public Guid? CategoryId { get; private set; }

    public DuplicateKind Duplicate { get; private set; }

    public Guid? DuplicateOfTransactionId { get; private set; }

    public ImportDecision Decision { get; private set; }

    public Guid? CreatedTransactionId { get; private set; }

    public bool IsValid => Issues.Count == 0 && Date is not null && Amount is not null and not 0m;

    public bool IsExpense => Amount < 0m;

    internal void Decide(ImportDecision decision, Guid? categoryId)
    {
        Decision = decision;
        CategoryId = categoryId;
    }

    internal void Link(Guid? transactionId) => CreatedTransactionId = transactionId;
}

/// <summary>Regra de categorização do workspace (docs/09 <c>categorization_rules</c>), sem regex (BR-IMP-009).</summary>
public sealed class CategorizationRule : Entity, IWorkspaceOwned, IAuditable
{
    public const int PatternMaxLength = 100;

    private CategorizationRule()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public RuleMatchType MatchType { get; private set; }

    public string Pattern { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public bool IsExpense { get; private set; }

    public int HitCount { get; private set; }

    public DateTimeOffset? LastHitAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public static Result<CategorizationRule> Create(Guid workspaceId, RuleMatchType matchType, string text, Guid categoryId, bool isExpense)
    {
        var pattern = MerchantNormalizer.Normalize(text);
        if (pattern.Length is < 2 or > PatternMaxLength || !Enum.IsDefined(matchType))
        {
            return ImportErrors.InvalidRule;
        }

        return new CategorizationRule { WorkspaceId = Guard.NotEmpty(workspaceId), MatchType = matchType, Pattern = pattern, CategoryId = Guard.NotEmpty(categoryId), IsExpense = isExpense };
    }

    public void ChangeCategory(Guid categoryId) => CategoryId = Guard.NotEmpty(categoryId);

    public void Hit(DateTimeOffset now)
    {
        HitCount++;
        LastHitAt = now;
    }
}

public static class ImportErrors
{
    public static readonly Error TooLarge = Error.Validation("Import.TooLarge", "O arquivo passa de 5 MB.");
    public static readonly Error TooManyRows = Error.Validation("Import.TooManyRows", $"O arquivo passa de {ImportBatch.MaxRows} lançamentos. Divida em arquivos menores.");
    public static readonly Error NoRows = Error.Validation("Import.NoRows", "Nenhum lançamento encontrado no arquivo.");
    public static readonly Error NotFound = Error.NotFound("Import.NotFound", "Importação não encontrada.");
    public static readonly Error NotEditable = Error.Conflict("Import.NotEditable", "Esta importação já foi concluída ou cancelada.");
    public static readonly Error RowNotFound = Error.NotFound("Import.RowNotFound", "Linha não encontrada.");
    public static readonly Error RowHasIssues = Error.Validation("Import.RowHasIssues", "Esta linha tem data ou valor não reconhecidos e não pode ser importada.");
    public static readonly Error MissingCategory = Error.Validation("Import.MissingCategory", "Escolha a categoria das linhas marcadas para importar.");
    public static readonly Error InvalidMapping = Error.Validation("Import.InvalidMapping", "Escolha colunas diferentes para data, descrição e valor.");
    public static readonly Error NothingToImport = Error.Validation("Import.NothingToImport", "Marque ao menos uma linha para importar.");
    public static readonly Error UndoExpired = Error.Conflict("Import.UndoExpired", "Só é possível desfazer uma importação concluída nos últimos 7 dias.");
    public static readonly Error InvalidRule = Error.Validation("Import.InvalidRule", "O texto da regra precisa ter de 2 a 100 caracteres.");
    public static readonly Error RuleNotFound = Error.NotFound("Import.RuleNotFound", "Regra não encontrada.");
}

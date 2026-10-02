using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Categories;

public enum CategoryKind
{
    Income = 1,
    Expense = 2,
}

/// <summary>BR-CAT-002: usada por reserva de emergência, indicadores e plano de recuperação.</summary>
public enum ExpenseClass
{
    Essential = 1,
    Discretionary = 2,
    DebtService = 3,
    SavingsInvestment = 4,
    Other = 5,
}

/// <summary>
/// Categoria de receita ou despesa do workspace (BR-CAT-001..007). No máximo 2 níveis. Categorias de sistema
/// (ajuste de saldo, transferência, pagamento de fatura) não são editáveis nem arquiváveis. Não há exclusão:
/// categoria sai de uso por arquivamento (BR-CAT-006).
/// </summary>
public sealed class Category : AggregateRoot, IWorkspaceOwned, IAuditable
{
    public const int NameMaxLength = 50;
    public const int IconMaxLength = 40;
    public const string DefaultIcon = "tag";
    public const string DefaultColor = "#475569";

    private Category()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid? ParentId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public CategoryKind Kind { get; private set; }

    /// <summary>Obrigatória em despesa e ausente em receita (BR-CAT-002).</summary>
    public ExpenseClass? ExpenseClass { get; private set; }

    /// <summary>Chave estável do catálogo padrão (ex.: <c>expense.moradia.aluguel</c>); nula em categorias do usuário.</summary>
    public string? SystemKey { get; private set; }

    public bool IsSystem { get; private set; }

    public string Icon { get; private set; } = DefaultIcon;

    public string Color { get; private set; } = DefaultColor;

    public bool Archived { get; private set; }

    public int SortOrder { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsSubcategory => ParentId is not null;

    /// <summary>Categoria criada pelo usuário. Subcategoria herda o tipo da mãe; a classe pode ser diferente.</summary>
    public static Result<Category> Create(Guid workspaceId, string name, CategoryKind kind, ExpenseClass? expenseClass, Category? parent, string? color = null, string? icon = null)
    {
        Guard.NotEmpty(workspaceId);
        if (parent is not null)
        {
            var check = CanBeParent(parent, workspaceId, kind);
            if (check.IsFailure)
            {
                return check.Error;
            }
        }

        var category = new Category { WorkspaceId = workspaceId, Kind = kind, ParentId = parent?.Id, SortOrder = int.MaxValue / 2 };
        var applied = category.Apply(name, expenseClass, color, icon);
        return applied.IsFailure ? applied.Error : category;
    }

    /// <summary>Categoria do catálogo padrão (FIN-034): editável pelo usuário, identificada pela chave estável.</summary>
    public static Category Default(Guid workspaceId, string systemKey, string name, CategoryKind kind, ExpenseClass? expenseClass, Category? parent, string color, int sortOrder) =>
        Seed(workspaceId, systemKey, name, kind, expenseClass, parent, color, sortOrder, isSystem: false);

    /// <summary>Categoria de sistema (BR-CAT-004): só o próprio sistema a usa; fica fora de relatórios e indicadores.</summary>
    public static Category System(Guid workspaceId, string systemKey, string name, CategoryKind kind, ExpenseClass? expenseClass) =>
        Seed(workspaceId, systemKey, name, kind, expenseClass, null, DefaultColor, int.MaxValue, isSystem: true);

    public Result Update(string name, ExpenseClass? expenseClass, string? color, string? icon) =>
        IsSystem ? CategoryErrors.SystemCategory : Apply(name, expenseClass, color, icon);

    public Result Archive()
    {
        if (IsSystem)
        {
            return CategoryErrors.SystemCategory;
        }

        if (Archived)
        {
            return CategoryErrors.AlreadyArchived;
        }

        Archived = true;
        return Result.Success();
    }

    /// <summary>Subcategoria só volta se a mãe estiver ativa (senão ficaria órfã nas listas).</summary>
    public Result Unarchive(Category? parent)
    {
        if (!Archived)
        {
            return CategoryErrors.NotArchived;
        }

        if (parent is { Archived: true })
        {
            return CategoryErrors.ParentArchived;
        }

        Archived = false;
        return Result.Success();
    }

    /// <summary>BR-CAT-001: só categoria de 1º nível, ativa, não de sistema, do mesmo workspace e tipo pode ter filhas.</summary>
    public static Result CanBeParent(Category parent, Guid workspaceId, CategoryKind kind)
    {
        if (parent.WorkspaceId != workspaceId)
        {
            return CategoryErrors.NotFound;
        }

        if (parent.IsSubcategory)
        {
            return CategoryErrors.TooDeep;
        }

        if (parent.IsSystem || parent.Archived)
        {
            return CategoryErrors.InvalidParent;
        }

        return parent.Kind != kind ? CategoryErrors.KindMismatch : Result.Success();
    }

    public static string? NormalizeName(string? name)
    {
        var trimmed = string.Join(' ', (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return trimmed.Length is >= 1 and <= NameMaxLength ? trimmed : null;
    }

    private static Category Seed(Guid workspaceId, string systemKey, string name, CategoryKind kind, ExpenseClass? expenseClass, Category? parent, string color, int sortOrder, bool isSystem)
    {
        Guard.NotEmpty(workspaceId);
        var category = new Category
        {
            WorkspaceId = workspaceId,
            ParentId = parent?.Id,
            Kind = kind,
            SystemKey = Guard.NotNullOrWhiteSpace(systemKey),
            IsSystem = isSystem,
            SortOrder = sortOrder,
        };
        var applied = category.Apply(name, expenseClass, color, null);
        return applied.IsSuccess ? category : throw new ArgumentException($"Categoria padrão inválida: {systemKey} ({applied.Error.Code}).");
    }

    private Result Apply(string name, ExpenseClass? expenseClass, string? color, string? icon)
    {
        var normalized = NormalizeName(name);
        if (normalized is null)
        {
            return CategoryErrors.InvalidName;
        }

        if ((Kind == CategoryKind.Expense) != expenseClass.HasValue || (expenseClass is { } value && !Enum.IsDefined(value)))
        {
            return CategoryErrors.InvalidExpenseClass;
        }

        if (color is not null && !HexColor.IsValid(color))
        {
            return CategoryErrors.InvalidAppearance;
        }

        if (icon is { Length: > IconMaxLength })
        {
            return CategoryErrors.InvalidAppearance;
        }

        Name = normalized;
        ExpenseClass = expenseClass;
        Color = color?.ToUpperInvariant() ?? Color;
        Icon = string.IsNullOrWhiteSpace(icon) ? Icon : icon.Trim();
        return Result.Success();
    }
}

public static class CategoryErrors
{
    public static readonly Error InvalidName = Error.Validation("Category.InvalidName", $"Informe um nome de 1 a {Category.NameMaxLength} caracteres.");
    public static readonly Error InvalidExpenseClass = Error.Validation("Category.InvalidExpenseClass", "Despesas precisam de uma classe (essencial, não essencial…); receitas não têm classe.");
    public static readonly Error InvalidAppearance = Error.Validation("Category.InvalidAppearance", "Cor ou ícone inválido.");
    public static readonly Error TooDeep = Error.Validation("Category.TooDeep", "Subcategorias não podem ter subcategorias (máximo de 2 níveis).");
    public static readonly Error InvalidParent = Error.Validation("Category.InvalidParent", "Essa categoria não pode receber subcategorias.");
    public static readonly Error KindMismatch = Error.Validation("Category.KindMismatch", "A subcategoria precisa ser do mesmo tipo (receita ou despesa) da categoria principal.");
    public static readonly Error SystemCategory = Error.Conflict("Category.System", "Categorias do sistema não podem ser alteradas nem arquivadas.");
    public static readonly Error DuplicateName = Error.Conflict("Category.DuplicateName", "Já existe uma categoria ativa com esse nome neste nível.");
    public static readonly Error NotFound = Error.NotFound("Category.NotFound", "Categoria não encontrada.");
    public static readonly Error AlreadyArchived = Error.Conflict("Category.AlreadyArchived", "A categoria já está arquivada.");
    public static readonly Error NotArchived = Error.Conflict("Category.NotArchived", "A categoria não está arquivada.");
    public static readonly Error InvalidMoveTarget = Error.Validation("Category.InvalidMoveTarget", "Escolha uma categoria ativa, do mesmo tipo e fora das que estão sendo arquivadas.");
    public static readonly Error ParentArchived = Error.Conflict("Category.ParentArchived", "Reative primeiro a categoria principal.");
}

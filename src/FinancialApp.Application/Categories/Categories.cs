using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Categories;

// ---------- Leitura ----------

public sealed record CategoryNode(
    Guid Id,
    Guid? ParentId,
    string Name,
    CategoryKind Kind,
    ExpenseClass? ExpenseClass,
    string Color,
    string Icon,
    bool Archived,
    IReadOnlyList<CategoryNode> Children);

/// <summary>Árvores de despesa e de receita, sem as categorias de sistema (BR-CAT-004: não usadas manualmente).</summary>
public sealed record CategoriesOverview(IReadOnlyList<CategoryNode> Expenses, IReadOnlyList<CategoryNode> Incomes, bool CanManage);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetCategoriesQuery(bool IncludeArchived = false) : IQuery<Result<CategoriesOverview>>;

public sealed class GetCategoriesHandler(IAppDbContext db, CurrentMembership membership) : IQueryHandler<GetCategoriesQuery, Result<CategoriesOverview>>
{
    public async Task<Result<CategoriesOverview>> Handle(GetCategoriesQuery query, CancellationToken cancellationToken)
    {
        var all = await db.Set<Category>().AsNoTracking()
            .Where(c => !c.IsSystem && (query.IncludeArchived || !c.Archived))
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .ToListAsync(cancellationToken);

        var children = all.Where(c => c.ParentId is not null).ToLookup(c => c.ParentId!.Value);
        CategoryNode ToNode(Category c) => new(c.Id, c.ParentId, c.Name, c.Kind, c.ExpenseClass, c.Color, c.Icon, c.Archived, [.. children[c.Id].Select(ToNode)]);
        IReadOnlyList<CategoryNode> Tree(CategoryKind kind) => [.. all.Where(c => c.ParentId is null && c.Kind == kind).Select(ToNode)];

        var canManage = membership.Role is { } role && RolePermissions.Allows(role, Permission.CategoriesManage);
        return new CategoriesOverview(Tree(CategoryKind.Expense), Tree(CategoryKind.Income), canManage);
    }
}

// ---------- Escrita ----------

/// <summary>FIN-035. Com <c>ParentId</c>, cria subcategoria do mesmo tipo da mãe.</summary>
[RequiresPermission(Permission.CategoriesManage)]
public sealed record CreateCategoryCommand(string Name, CategoryKind Kind, ExpenseClass? ExpenseClass, Guid? ParentId = null, string? Color = null, string? Icon = null) : ICommand<Result<Guid>>;

/// <summary>Tipo (receita/despesa) e posição na árvore não mudam (BR-CAT-007).</summary>
[RequiresPermission(Permission.CategoriesManage)]
public sealed record UpdateCategoryCommand(Guid CategoryId, string Name, ExpenseClass? ExpenseClass, string? Color = null, string? Icon = null) : ICommand<Result>;

/// <summary>
/// FIN-036. Arquivar a principal arquiva as subcategorias. Com <c>MoveToCategoryId</c>, os lançamentos da categoria
/// (e das subcategorias arquivadas junto) passam para a categoria escolhida, ativa e do mesmo tipo (BR-CAT-006).
/// Sem destino, os lançamentos mantêm a categoria arquivada no histórico.
/// </summary>
[RequiresPermission(Permission.CategoriesManage)]
public sealed record ArchiveCategoryCommand(Guid CategoryId, Guid? MoveToCategoryId = null) : ICommand<Result<int>>;

[RequiresPermission(Permission.CategoriesManage)]
public sealed record UnarchiveCategoryCommand(Guid CategoryId) : ICommand<Result>;

/// <summary>Recria do catálogo padrão o que estiver faltando (workspaces anteriores ao catálogo ou categorias padrão recusadas).</summary>
[RequiresPermission(Permission.CategoriesManage)]
public sealed record RestoreDefaultCategoriesCommand : ICommand<Result<int>>;

public sealed class CreateCategoryValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryValidator()
    {
        RuleFor(x => x.Name).Must(n => Category.NormalizeName(n) is not null).WithMessage($"Informe um nome de 1 a {Category.NameMaxLength} caracteres.");
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.ExpenseClass).NotNull().When(x => x.Kind == CategoryKind.Expense).WithMessage("Escolha a classe da despesa.");
        RuleFor(x => x.ExpenseClass).Null().When(x => x.Kind == CategoryKind.Income).WithMessage("Receitas não têm classe.");
        RuleFor(x => x.Color).Must(c => c is null || HexColor.IsValid(c)).WithMessage("Cor inválida.");
        RuleFor(x => x.Icon).MaximumLength(Category.IconMaxLength);
    }
}

public sealed class UpdateCategoryValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryValidator()
    {
        RuleFor(x => x.Name).Must(n => Category.NormalizeName(n) is not null).WithMessage($"Informe um nome de 1 a {Category.NameMaxLength} caracteres.");
        RuleFor(x => x.Color).Must(c => c is null || HexColor.IsValid(c)).WithMessage("Cor inválida.");
        RuleFor(x => x.Icon).MaximumLength(Category.IconMaxLength);
    }
}

public sealed class CategoryCommandHandlers(IAppDbContext db, ITenantContext tenant, IAuditService audit)
    : ICommandHandler<CreateCategoryCommand, Result<Guid>>,
      ICommandHandler<UpdateCategoryCommand, Result>,
      ICommandHandler<ArchiveCategoryCommand, Result<int>>,
      ICommandHandler<UnarchiveCategoryCommand, Result>,
      ICommandHandler<RestoreDefaultCategoriesCommand, Result<int>>
{
    public async Task<Result<Guid>> Handle(CreateCategoryCommand command, CancellationToken cancellationToken)
    {
        Category? parent = null;
        if (command.ParentId is { } parentId)
        {
            parent = await FindAsync(parentId, cancellationToken);
            if (parent is null)
            {
                return CategoryErrors.NotFound;
            }
        }

        var created = Category.Create(tenant.WorkspaceId, command.Name, command.Kind, command.ExpenseClass, parent, command.Color, command.Icon ?? parent?.Icon);
        if (created.IsFailure)
        {
            return created.Error;
        }

        if (await IsDuplicateAsync(created.Value, cancellationToken))
        {
            return CategoryErrors.DuplicateName;
        }

        db.Set<Category>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.CategoryCreated, nameof(Category), created.Value.Id), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(UpdateCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await FindAsync(command.CategoryId, cancellationToken);
        if (category is null)
        {
            return CategoryErrors.NotFound;
        }

        var updated = category.Update(command.Name, command.ExpenseClass, command.Color, command.Icon);
        if (updated.IsFailure)
        {
            return updated;
        }

        if (await IsDuplicateAsync(category, cancellationToken))
        {
            return CategoryErrors.DuplicateName;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.CategoryUpdated, nameof(Category), category.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<int>> Handle(ArchiveCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await FindAsync(command.CategoryId, cancellationToken);
        if (category is null)
        {
            return CategoryErrors.NotFound;
        }

        var children = await db.Set<Category>().Where(c => c.ParentId == category.Id && !c.Archived).ToListAsync(cancellationToken);
        var archivedIds = children.Select(c => c.Id).Append(category.Id).ToList();

        // Destino validado antes de qualquer alteração: falha não deixa nada arquivado no contexto.
        Category? target = null;
        if (command.MoveToCategoryId is { } targetId)
        {
            target = await FindAsync(targetId, cancellationToken);
            if (target is null || target.Archived || target.IsSystem || target.Kind != category.Kind || archivedIds.Contains(target.Id))
            {
                return CategoryErrors.InvalidMoveTarget;
            }
        }

        var archived = category.Archive();
        if (archived.IsFailure)
        {
            return archived.Error;
        }

        foreach (var child in children)
        {
            child.Archive();
        }

        var moved = 0;
        if (target is not null)
        {
            var transactions = await db.Set<Transaction>().Include(t => t.Splits)
                .Where(t => (t.CategoryId != null && archivedIds.Contains(t.CategoryId.Value)) || t.Splits.Any(s => archivedIds.Contains(s.CategoryId)))
                .ToListAsync(cancellationToken);
            var archivedSet = archivedIds.ToHashSet();
            foreach (var transaction in transactions)
            {
                if (transaction.Splits.Count > 0)
                {
                    transaction.RemapSplit(archivedSet, target.Id);
                }
                else
                {
                    transaction.Recategorize(target.Id);
                }
            }

            moved = transactions.Count;
        }

        await db.SaveChangesAsync(cancellationToken);
        var metadata = new Dictionary<string, string>
        {
            ["subcategories"] = children.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["movedTransactions"] = moved.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (command.MoveToCategoryId is { } to)
        {
            metadata["movedTo"] = to.ToString();
        }

        await audit.RecordAsync(new AuditEntry(AuditActions.CategoryArchived, nameof(Category), category.Id, metadata), cancellationToken);
        return moved;
    }

    public async Task<Result> Handle(UnarchiveCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await FindAsync(command.CategoryId, cancellationToken);
        if (category is null)
        {
            return CategoryErrors.NotFound;
        }

        var parent = category.ParentId is { } parentId ? await FindAsync(parentId, cancellationToken) : null;
        var unarchived = category.Unarchive(parent);
        if (unarchived.IsFailure)
        {
            return unarchived;
        }

        // Nome pode ter sido reutilizado enquanto estava arquivada (BR-CAT-005 vale entre não arquivadas).
        if (await IsDuplicateAsync(category, cancellationToken))
        {
            return CategoryErrors.DuplicateName;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.CategoryUnarchived, nameof(Category), category.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<int>> Handle(RestoreDefaultCategoriesCommand command, CancellationToken cancellationToken)
    {
        var existing = await db.Set<Category>().Where(c => c.SystemKey != null).ToListAsync(cancellationToken);
        var keys = existing.Select(c => c.SystemKey!).ToHashSet();
        var parents = existing.Where(c => c.ParentId is null).ToDictionary(c => c.SystemKey!);

        // Nome já usado por categoria do usuário no mesmo nível: não cria a padrão (evita duplicidade, BR-CAT-005).
        var activeNames = (await db.Set<Category>().Where(c => !c.Archived)
                .Select(c => new { c.ParentId, c.Kind, c.Name })
                .ToListAsync(cancellationToken))
            .Select(c => (c.ParentId, c.Kind, c.Name.ToLowerInvariant()))
            .ToHashSet();

        var missing = DefaultCategories.BuildMissing(tenant.WorkspaceId, keys, parents)
            .Where(c => !activeNames.Contains((c.ParentId, c.Kind, c.Name.ToLowerInvariant())))
            .ToList();

        // Filhas cuja mãe foi descartada acima ficariam órfãs: só entram se a mãe entrar ou já existir.
        var created = missing.Select(c => c.Id).Concat(existing.Select(c => c.Id)).ToHashSet();
        missing = [.. missing.Where(c => c.ParentId is null || created.Contains(c.ParentId.Value))];
        if (missing.Count == 0)
        {
            return 0;
        }

        db.Set<Category>().AddRange(missing);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry(AuditActions.CategoriesRestored, nameof(Category), null, new Dictionary<string, string> { ["created"] = missing.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }),
            cancellationToken);
        return missing.Count;
    }

    private Task<bool> IsDuplicateAsync(Category category, CancellationToken cancellationToken)
    {
        var name = category.Name.ToLower();
        return db.Set<Category>().AnyAsync(
            c => c.Id != category.Id && !c.Archived && c.Kind == category.Kind && c.ParentId == category.ParentId && c.Name.ToLower() == name,
            cancellationToken);
    }

    private Task<Category?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Set<Category>().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
}

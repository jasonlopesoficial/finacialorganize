using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Transactions;

/// <summary>Validações de lançamento que dependem do banco: conta, categoria, responsável, etiquetas e BR-MEM-008.</summary>
public sealed class TransactionSupport(IAppDbContext db, ITenantContext tenant, ICurrentUser currentUser, CurrentMembership membership)
{
    private Guid? _myMemberId;
    private bool _memberResolved;

    /// <summary>Conta ativa do workspace (arquivada não recebe lançamentos, BR-ACC-009).</summary>
    public async Task<Result> EnsureAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Set<Account>().AnyAsync(a => a.Id == accountId && a.Status == AccountStatus.Active, cancellationToken)
            ? Result.Success()
            : TransactionErrors.AccountNotFound;

    /// <summary>Categoria ativa, do tipo do lançamento e não de sistema (BR-CAT-004).</summary>
    public async Task<Result> EnsureCategoryAsync(Guid categoryId, TransactionType type, CancellationToken cancellationToken)
    {
        var category = await db.Set<Category>().AsNoTracking()
            .Where(c => c.Id == categoryId && !c.Archived && !c.IsSystem)
            .Select(c => new { c.Kind })
            .SingleOrDefaultAsync(cancellationToken);
        if (category is null)
        {
            return TransactionErrors.CategoryNotFound;
        }

        var expected = type == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;
        return category.Kind == expected ? Result.Success() : TransactionErrors.CategoryKindMismatch;
    }

    /// <summary>Responsável informado (membro ativo) ou, por padrão, o membro de quem registra (BR-TXN-014).</summary>
    public async Task<Result<Guid?>> ResolveResponsibleAsync(Guid? memberId, CancellationToken cancellationToken)
    {
        if (memberId is null)
        {
            return await MyMemberIdAsync(cancellationToken);
        }

        var exists = await db.Set<WorkspaceMember>().AnyAsync(m => m.Id == memberId && m.Status == MemberStatus.Active, cancellationToken);
        return exists ? memberId : TransactionErrors.ResponsibleNotFound;
    }

    /// <summary>BR-MEM-008: Member só altera o que registrou ou pelo que é responsável; Owner/Admin alteram tudo.</summary>
    public async Task<Result> EnsureCanModifyAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        if (membership.Role is WorkspaceRole.Owner or WorkspaceRole.Admin)
        {
            return Result.Success();
        }

        if (transaction.CreatedByUserId == currentUser.UserId)
        {
            return Result.Success();
        }

        var mine = await MyMemberIdAsync(cancellationToken);
        return mine is not null && transaction.ResponsibleMemberId == mine ? Result.Success() : TransactionErrors.NotOwner;
    }

    public bool CanModify(Guid? createdBy, Guid? responsibleMemberId, Guid? myMemberId) =>
        membership.Role is WorkspaceRole.Owner or WorkspaceRole.Admin
        || (membership.Role == WorkspaceRole.Member && (createdBy == currentUser.UserId || (myMemberId is not null && responsibleMemberId == myMemberId)));

    public async Task<Guid?> MyMemberIdAsync(CancellationToken cancellationToken)
    {
        if (!_memberResolved)
        {
            var userId = currentUser.UserId;
            _myMemberId = userId is null
                ? null
                : await db.Set<WorkspaceMember>()
                    .Where(m => m.UserId == userId && m.Status == MemberStatus.Active)
                    .Select(m => (Guid?)m.Id)
                    .FirstOrDefaultAsync(cancellationToken);
            _memberResolved = true;
        }

        return _myMemberId;
    }

    /// <summary>Etiquetas por nome; as que não existem são criadas (BR-CAT-008: nome único sem diferenciar maiúsculas/acentos).</summary>
    public async Task<Result<IReadOnlyList<Guid>>> ResolveTagsAsync(IReadOnlyCollection<string>? names, CancellationToken cancellationToken)
    {
        if (names is null || names.Count == 0)
        {
            return Result.Success<IReadOnlyList<Guid>>([]);
        }

        var wanted = new List<Tag>();
        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            var created = Tag.Create(tenant.WorkspaceId, name);
            if (created.IsFailure)
            {
                return created.Error;
            }

            if (wanted.All(t => t.NameNormalized != created.Value.NameNormalized))
            {
                wanted.Add(created.Value);
            }
        }

        if (wanted.Count > Transaction.MaxTags)
        {
            return TransactionErrors.TooManyTags;
        }

        var normalized = wanted.Select(t => t.NameNormalized).ToList();
        var existing = await db.Set<Tag>().Where(t => normalized.Contains(t.NameNormalized)).ToListAsync(cancellationToken);
        var ids = new List<Guid>();
        foreach (var tag in wanted)
        {
            var match = existing.FirstOrDefault(e => e.NameNormalized == tag.NameNormalized);
            if (match is null)
            {
                db.Set<Tag>().Add(tag);
                match = tag;
            }

            ids.Add(match.Id);
        }

        return ids;
    }

    /// <summary>
    /// Lançamentos que mudam juntos: as duas pontas de uma transferência ou todas as parcelas de uma compra
    /// parcelada (cancelar/excluir a compra inteira); senão, o próprio lançamento.
    /// </summary>
    public async Task<IReadOnlyList<Transaction>> LoadWithPartnerAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var transaction = await db.Set<Transaction>().Include(t => t.Tags).SingleOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
        if (transaction is null)
        {
            return [];
        }

        if (transaction.TransferGroupId is { } group)
        {
            return await db.Set<Transaction>().Include(t => t.Tags).Where(t => t.TransferGroupId == group).OrderBy(t => t.TransferDirection).ToListAsync(cancellationToken);
        }

        if (transaction.InstallmentPlanId is { } plan)
        {
            return await db.Set<Transaction>().Include(t => t.Tags).Where(t => t.InstallmentPlanId == plan).OrderBy(t => t.InstallmentNumber).ToListAsync(cancellationToken);
        }

        return [transaction];
    }

    /// <summary>Concorrência otimista (xmin): outra pessoa alterou no meio do caminho.</summary>
    public async Task<Result> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return TransactionErrors.ConcurrentChange;
        }
    }
}

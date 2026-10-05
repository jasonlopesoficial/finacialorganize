using System.Globalization;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Family;
using FinancialApp.Domain.Family;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Family;

/// <summary>Recursos de família avançada (T-303): só em espaço familiar e com a flag <c>FamilySharing</c> ligada.</summary>
public sealed class FamilySharingGate(IAppDbContext db, ITenantContext tenant, IFeatureFlags flags)
{
    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken) =>
        await flags.IsEnabledAsync(FeatureFlagNames.FamilySharing, cancellationToken)
        && await db.Set<Workspace>().AnyAsync(w => w.Id == tenant.WorkspaceId && w.Type == WorkspaceType.Family, cancellationToken);

    public async Task<Result> EnsureAsync(CancellationToken cancellationToken) =>
        await IsAvailableAsync(cancellationToken) ? Result.Success() : FamilyErrors.Disabled;
}

public sealed record SharePart(Guid MemberId, decimal Amount);

/// <summary>
/// T-303: rateia a despesa entre membros; quem pagou é o responsável. Lista vazia desfaz. Mesmas regras de quem pode
/// alterar o lançamento (BR-MEM-008).
/// </summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record SetTransactionSharesCommand(Guid TransactionId, IReadOnlyList<SharePart> Parts) : ICommand<Result>;

public sealed class SetTransactionSharesValidator : AbstractValidator<SetTransactionSharesCommand>
{
    public SetTransactionSharesValidator()
    {
        RuleFor(x => x.Parts).NotNull();
        RuleForEach(x => x.Parts).ChildRules(part =>
        {
            part.RuleFor(p => p.MemberId).NotEmpty().WithMessage("Escolha o membro de cada parte.");
            part.RuleFor(p => p.Amount).GreaterThan(0m).WithMessage("Cada parte precisa de valor maior que zero.");
        });
    }
}

public sealed class SetTransactionSharesHandler(IAppDbContext db, FamilySharingGate gate, TransactionSupport support, IAuditService audit)
    : ICommandHandler<SetTransactionSharesCommand, Result>
{
    public async Task<Result> Handle(SetTransactionSharesCommand command, CancellationToken cancellationToken)
    {
        var available = await gate.EnsureAsync(cancellationToken);
        if (available.IsFailure)
        {
            return available;
        }

        var transaction = await db.Set<Transaction>().Include(t => t.Shares).SingleOrDefaultAsync(t => t.Id == command.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return TransactionErrors.NotFound;
        }

        var allowed = await support.EnsureCanModifyAsync(transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var ids = command.Parts.Select(p => p.MemberId).Distinct().ToList();
        var active = await db.Set<WorkspaceMember>().CountAsync(m => ids.Contains(m.Id) && m.Status == MemberStatus.Active, cancellationToken);
        if (active != ids.Count)
        {
            return TransactionErrors.ShareMemberNotFound;
        }

        var shared = transaction.SetShares([.. command.Parts.Select(p => (p.MemberId, p.Amount))]);
        if (shared.IsFailure)
        {
            return shared;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry(
                command.Parts.Count == 0 ? "family.share.removed" : "family.share.set",
                nameof(Transaction),
                transaction.Id,
                new Dictionary<string, string> { ["parts"] = command.Parts.Count.ToString(CultureInfo.InvariantCulture) }),
            cancellationToken);
        return Result.Success();
    }
}

public sealed record CategoryAmount(string Category, decimal Amount);

/// <summary>
/// Um membro no mês. <c>Paid</c>: despesas de que é responsável (o que saiu do bolso dele). <c>Consumption</c>: o que
/// ficou para ele (despesas não rateadas de que é responsável + as partes dele nos rateios).
/// </summary>
public sealed record MemberMonthView(Guid MemberId, string Name, WorkspaceRole Role, decimal Income, decimal Paid, decimal Consumption, IReadOnlyList<CategoryAmount> TopCategories);

public sealed record ShareView(string Name, decimal Amount);

public sealed record SharedExpenseView(Guid TransactionId, DateOnly Date, string Description, decimal Total, string PayerName, IReadOnlyList<ShareView> Shares);

public sealed record SettlementView(Guid Id, DateOnly Date, string FromName, string ToName, decimal Amount, string? Notes, bool CanDelete);

public sealed record MemberOption(Guid MemberId, string Name);

public sealed record FamilyOverview(
    DateOnly Month,
    IReadOnlyList<MemberMonthView> Members,
    decimal UnassignedIncome,
    decimal UnassignedExpenses,
    IReadOnlyList<MemberBalance> Balances,
    IReadOnlyList<SuggestedTransfer> Transfers,
    IReadOnlyList<SharedExpenseView> RecentShared,
    IReadOnlyList<SettlementView> Settlements,
    IReadOnlyList<MemberOption> ActiveMembers,
    Guid? MyMemberId,
    bool CanRecordAny,
    bool CanRecordOwn,
    string EngineVersion,
    DateOnly Today);

/// <summary>
/// T-303: visão por membro no mês (por competência; sem transferências, pagamentos de fatura nem ajustes automáticos)
/// e o saldo do rateio entre todos, de todo o período, com os acertos sugeridos.
/// </summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetFamilyOverviewQuery(DateOnly? Month = null) : IQuery<Result<FamilyOverview>>;

public sealed class GetFamilyOverviewHandler(
    IAppDbContext db,
    ITenantContext tenant,
    FamilySharingGate gate,
    WorkspaceClock workspaceClock,
    CurrentMembership membership,
    ICurrentUser currentUser) : IQueryHandler<GetFamilyOverviewQuery, Result<FamilyOverview>>
{
    private const int RecentCount = 10;
    private static readonly FamilyBalanceEngine Engine = new();

    public async Task<Result<FamilyOverview>> Handle(GetFamilyOverviewQuery query, CancellationToken cancellationToken)
    {
        var available = await gate.EnsureAsync(cancellationToken);
        if (available.IsFailure)
        {
            return available.Error;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var month = query.Month is { } m ? new DateOnly(m.Year, m.Month, 1) : new DateOnly(today.Year, today.Month, 1);
        var members = await db.Set<WorkspaceMember>().AsNoTracking().ToListAsync(cancellationToken);
        var names = members.ToDictionary(x => x.Id, x => x.DisplayName);
        var active = members.Where(x => x.Status == MemberStatus.Active).OrderBy(x => x.Role).ThenBy(x => x.DisplayName, StringComparer.Ordinal).ToList();
        var categories = await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => (c.Name, c.ParentId), cancellationToken);

        var monthRows = await db.Set<Transaction>().AsNoTracking()
            .Where(t => (t.Type == TransactionType.Income || t.Type == TransactionType.Expense)
                && t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                && t.CompetenceDate >= month && t.CompetenceDate < month.AddMonths(1))
            .Select(t => new { t.Type, Amount = t.Amount.Amount, t.ResponsibleMemberId, t.CategoryId, Shares = t.Shares.Select(s => new { s.MemberId, s.Amount }).ToList() })
            .ToListAsync(cancellationToken);

        string TopCategory(Guid? id)
        {
            if (id is not { } cid || !categories.TryGetValue(cid, out var category))
            {
                return "Sem categoria";
            }

            return category.ParentId is { } parent && categories.TryGetValue(parent, out var main) ? main.Name : category.Name;
        }

        // Consumo: cada despesa vira linhas (membro, categoria, valor): a parte de cada um no rateio ou o total para o responsável.
        var consumption = monthRows.Where(r => r.Type == TransactionType.Expense)
            .SelectMany(r => r.Shares.Count > 0
                ? r.Shares.Select(s => (Member: (Guid?)s.MemberId, Category: TopCategory(r.CategoryId), s.Amount))
                : [(Member: r.ResponsibleMemberId, Category: TopCategory(r.CategoryId), r.Amount)])
            .ToList();

        var memberViews = active.Select(x => new MemberMonthView(
                x.Id,
                x.DisplayName,
                x.Role,
                monthRows.Where(r => r.Type == TransactionType.Income && r.ResponsibleMemberId == x.Id).Sum(r => r.Amount),
                monthRows.Where(r => r.Type == TransactionType.Expense && r.ResponsibleMemberId == x.Id).Sum(r => r.Amount),
                consumption.Where(c => c.Member == x.Id).Sum(c => c.Amount),
                [.. consumption.Where(c => c.Member == x.Id).GroupBy(c => c.Category).Select(g => new CategoryAmount(g.Key, g.Sum(c => c.Amount)))
                    .OrderByDescending(c => c.Amount).ThenBy(c => c.Category, StringComparer.Ordinal).Take(3)]))
            .ToList();

        // Saldo do rateio: todas as despesas rateadas e acertos, de qualquer mês.
        var shared = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Type == TransactionType.Expense && t.Status != TransactionStatus.Canceled && t.ResponsibleMemberId != null && t.Shares.Any())
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
            .Select(t => new { t.Id, t.Date, t.Description, Amount = t.Amount.Amount, Payer = t.ResponsibleMemberId!.Value, Shares = t.Shares.Select(s => new { s.MemberId, s.Amount }).ToList() })
            .ToListAsync(cancellationToken);
        var settlements = await db.Set<MemberSettlement>().AsNoTracking().OrderByDescending(s => s.Date).ThenByDescending(s => s.CreatedAt).ToListAsync(cancellationToken);

        var result = Engine.Calculate(new FamilyBalanceInput(
            tenant.WorkspaceId,
            today,
            Money.DefaultCurrency,
            [.. members.Select(x => new FamilyMember(x.Id, x.DisplayName))],
            [.. shared.Select(s => new SharedExpense(s.Id, s.Date, s.Description, s.Payer, [.. s.Shares.Select(p => new MemberShare(p.MemberId, p.Amount))]))],
            [.. settlements.Select(s => new SettlementFact(s.FromMemberId, s.ToMemberId, s.Amount))]));

        var myMember = active.FirstOrDefault(x => x.UserId == currentUser.UserId)?.Id;
        var canAny = membership.Role is WorkspaceRole.Owner or WorkspaceRole.Admin;
        var canOwn = canAny || membership.Role == WorkspaceRole.Member;
        string Name(Guid id) => names.GetValueOrDefault(id) ?? "Ex-membro";

        return new FamilyOverview(
            month,
            memberViews,
            monthRows.Where(r => r.Type == TransactionType.Income && r.ResponsibleMemberId is null).Sum(r => r.Amount),
            monthRows.Where(r => r.Type == TransactionType.Expense && r.ResponsibleMemberId is null).Sum(r => r.Amount),
            result.Value.Balances,
            result.Value.Transfers,
            [.. shared.Take(RecentCount).Select(s => new SharedExpenseView(s.Id, s.Date, s.Description, s.Amount, Name(s.Payer), [.. s.Shares.Select(p => new ShareView(Name(p.MemberId), p.Amount))]))],
            [.. settlements.Take(20).Select(s => new SettlementView(
                s.Id, s.Date, Name(s.FromMemberId), Name(s.ToMemberId), s.Amount, s.Notes,
                canAny || (canOwn && (s.CreatedByUserId == currentUser.UserId || s.FromMemberId == myMember || s.ToMemberId == myMember))))],
            [.. active.Select(x => new MemberOption(x.Id, x.DisplayName))],
            myMember,
            canAny,
            canOwn,
            result.Version.ToString(),
            today);
    }
}

/// <summary>T-303: registra um acerto feito entre membros. Member só registra acertos de que participa.</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record RecordSettlementCommand(Guid FromMemberId, Guid ToMemberId, decimal Amount, DateOnly Date, string? Notes) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.TransactionsWrite)]
public sealed record DeleteSettlementCommand(Guid SettlementId) : ICommand<Result>;

public sealed class SettlementHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    FamilySharingGate gate,
    TransactionSupport support,
    CurrentMembership membership,
    ICurrentUser currentUser,
    WorkspaceClock workspaceClock,
    IAuditService audit)
    : ICommandHandler<RecordSettlementCommand, Result<Guid>>, ICommandHandler<DeleteSettlementCommand, Result>
{
    public async Task<Result<Guid>> Handle(RecordSettlementCommand command, CancellationToken cancellationToken)
    {
        var available = await gate.EnsureAsync(cancellationToken);
        if (available.IsFailure)
        {
            return available.Error;
        }

        var ids = new[] { command.FromMemberId, command.ToMemberId };
        if (await db.Set<WorkspaceMember>().CountAsync(m => ids.Contains(m.Id), cancellationToken) != ids.Distinct().Count())
        {
            return FamilyErrors.MemberNotFound;
        }

        if (!await ParticipatesOrManagesAsync(command.FromMemberId, command.ToMemberId, null, cancellationToken))
        {
            return FamilyErrors.NotYourSettlement;
        }

        var recorded = MemberSettlement.Record(tenant.WorkspaceId, command.FromMemberId, command.ToMemberId, command.Amount, command.Date, command.Notes, await workspaceClock.TodayAsync(cancellationToken));
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        db.Set<MemberSettlement>().Add(recorded.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry("family.settlement.recorded", nameof(MemberSettlement), recorded.Value.Id, new Dictionary<string, string> { ["amount"] = command.Amount.ToString(CultureInfo.InvariantCulture) }),
            cancellationToken);
        return recorded.Value.Id;
    }

    public async Task<Result> Handle(DeleteSettlementCommand command, CancellationToken cancellationToken)
    {
        var available = await gate.EnsureAsync(cancellationToken);
        if (available.IsFailure)
        {
            return available;
        }

        var settlement = await db.Set<MemberSettlement>().SingleOrDefaultAsync(s => s.Id == command.SettlementId, cancellationToken);
        if (settlement is null)
        {
            return FamilyErrors.SettlementNotFound;
        }

        if (!await ParticipatesOrManagesAsync(settlement.FromMemberId, settlement.ToMemberId, settlement.CreatedByUserId, cancellationToken))
        {
            return FamilyErrors.NotYourSettlement;
        }

        db.Set<MemberSettlement>().Remove(settlement);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("family.settlement.deleted", nameof(MemberSettlement), settlement.Id), cancellationToken);
        return Result.Success();
    }

    /// <summary>Owner/Admin registram qualquer acerto; Member, só os que envolvem a si mesmo (ou que ele registrou).</summary>
    private async Task<bool> ParticipatesOrManagesAsync(Guid from, Guid to, Guid? createdBy, CancellationToken cancellationToken)
    {
        if (membership.Role is WorkspaceRole.Owner or WorkspaceRole.Admin)
        {
            return true;
        }

        var mine = await support.MyMemberIdAsync(cancellationToken);
        return (mine is not null && (from == mine || to == mine)) || (createdBy is not null && createdBy == currentUser.UserId);
    }
}

public sealed record ShareOptions(bool Available, IReadOnlyList<MemberOption> Members);

/// <summary>Se o rateio está disponível neste espaço e quem pode participar (para menus e formulários).</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetShareOptionsQuery : IQuery<Result<ShareOptions>>;

public sealed class GetShareOptionsHandler(IAppDbContext db, FamilySharingGate gate) : IQueryHandler<GetShareOptionsQuery, Result<ShareOptions>>
{
    public async Task<Result<ShareOptions>> Handle(GetShareOptionsQuery query, CancellationToken cancellationToken)
    {
        if (!await gate.IsAvailableAsync(cancellationToken))
        {
            return new ShareOptions(false, []);
        }

        var members = await db.Set<WorkspaceMember>().AsNoTracking()
            .Where(m => m.Status == MemberStatus.Active)
            .OrderBy(m => m.Role).ThenBy(m => m.DisplayName)
            .Select(m => new MemberOption(m.Id, m.DisplayName))
            .ToListAsync(cancellationToken);
        return new ShareOptions(true, members);
    }
}

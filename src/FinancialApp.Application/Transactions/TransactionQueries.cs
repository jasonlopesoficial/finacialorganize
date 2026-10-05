using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Transactions;

/// <summary>Recortes da lista (FIN-029/030). "A pagar"/"A receber" = pendentes, mais antigos primeiro.</summary>
public enum TransactionView
{
    All = 0,
    Expenses = 1,
    Incomes = 2,
    Transfers = 3,
    ToPay = 4,
    ToReceive = 5,
}

public enum TransactionStatusFilter
{
    All = 0,
    Pending = 1,
    Paid = 2,
    Overdue = 3,
    Canceled = 4,
}

public sealed record TransactionListItem(
    Guid Id,
    TransactionType Type,
    TransactionStatus Status,
    bool IsOverdue,
    string Description,
    decimal Amount,
    decimal SignedAmount,
    DateOnly Date,
    DateOnly? DueDate,
    DateOnly CompetenceDate,
    Guid? AccountId,
    string? AccountName,
    Guid? CategoryId,
    string? CategoryName,
    string? CategoryParentName,
    string? CategoryColor,
    Guid? TransferGroupId,
    string? CounterpartAccountName,
    IReadOnlyList<string> Tags,
    string? Notes,
    TransactionSource Source,
    bool CanModify,
    Guid? CreditCardId = null,
    string? CreditCardName = null,
    int? InstallmentNumber = null,
    int? InstallmentCount = null,
    Guid? RecurringTransactionId = null,
    DateOnly? OccurrenceDate = null,
    IReadOnlyList<SplitPartView>? Splits = null,
    Guid? InstallmentPlanId = null,
    int AttachmentCount = 0,
    IReadOnlyList<SharePartView>? Shares = null,
    Guid? ResponsibleMemberId = null);

/// <summary>Parte de um membro no rateio (T-303).</summary>
public sealed record SharePartView(Guid MemberId, decimal Amount);

/// <summary>Parte de um lançamento dividido (FIN-033).</summary>
public sealed record SplitPartView(Guid CategoryId, string CategoryName, string? Color, decimal Amount);

/// <param name="Income">Receitas do recorte (sem transferências, canceladas e ajustes de saldo).</param>
/// <param name="Expense">Despesas do recorte (sem transferências, canceladas e ajustes de saldo).</param>
public sealed record TransactionTotals(decimal Income, decimal Expense);

public sealed record TransactionPage(
    IReadOnlyList<TransactionListItem> Items,
    int Total,
    int Page,
    int PageSize,
    TransactionTotals Totals,
    DateOnly Today,
    bool CanCreate);

/// <summary>
/// Lista paginada no servidor. Período pela <b>competência</b> (BR-TXN-007: parcela de novembro aparece em
/// novembro, salário de setembro recebido em outubro aparece em setembro). "A pagar"/"A receber" e "Atrasadas"
/// usam o vencimento. Busca sem acento nem maiúsculas.
/// </summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetTransactionsQuery(
    DateOnly? From = null,
    DateOnly? To = null,
    TransactionView View = TransactionView.All,
    TransactionStatusFilter Status = TransactionStatusFilter.All,
    Guid? AccountId = null,
    Guid? CategoryId = null,
    Guid? TagId = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 50,
    Guid? CreditCardId = null,
    Guid? InvoiceId = null) : IQuery<Result<TransactionPage>>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetTransactionQuery(Guid TransactionId) : IQuery<Result<TransactionListItem>>;

public sealed record TagView(Guid Id, string Name, int Usage);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetTagsQuery : IQuery<Result<IReadOnlyList<TagView>>>;

public sealed class TransactionQueryHandlers(IAppDbContext db, TransactionSupport support, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetTransactionsQuery, Result<TransactionPage>>,
      IQueryHandler<GetTransactionQuery, Result<TransactionListItem>>,
      IQueryHandler<GetTagsQuery, Result<IReadOnlyList<TagView>>>
{
    public const int MaxPageSize = 200;

    public async Task<Result<TransactionPage>> Handle(GetTransactionsQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var filtered = await FilterAsync(query, today, cancellationToken);

        var total = await filtered.CountAsync(cancellationToken);
        var totals = await filtered
            // Ajustes de saldo (Source = System) não são receita nem despesa de verdade (BR-ACC-007).
            .Where(t => t.Status != TransactionStatus.Canceled && t.Type != TransactionType.Transfer && t.Source != TransactionSource.System)
            .GroupBy(_ => 1)
            .Select(g => new TransactionTotals(
                g.Sum(t => t.Type == TransactionType.Income ? t.Amount.Amount : 0m),
                g.Sum(t => t.Type == TransactionType.Expense ? t.Amount.Amount : 0m)))
            .SingleOrDefaultAsync(cancellationToken) ?? new TransactionTotals(0m, 0m);

        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var page = Math.Max(query.Page, 1);
        var pendingFirst = query.View is TransactionView.ToPay or TransactionView.ToReceive || query.Status is TransactionStatusFilter.Pending or TransactionStatusFilter.Overdue;
        var ordered = pendingFirst
            ? filtered.OrderBy(t => t.Date).ThenBy(t => t.CreatedAt)
            : filtered.OrderByDescending(t => t.Date).ThenByDescending(t => t.CreatedAt);
        var rows = await ordered.Include(t => t.Tags).Include(t => t.Splits).Include(t => t.Shares).Skip((page - 1) * pageSize).Take(pageSize).AsNoTracking().ToListAsync(cancellationToken);

        var items = await ToItemsAsync(rows, today, cancellationToken);
        var canCreate = membership.Role is { } role && RolePermissions.Allows(role, Permission.TransactionsWrite);
        return new TransactionPage(items, total, page, pageSize, totals, today, canCreate);
    }

    public async Task<Result<TransactionListItem>> Handle(GetTransactionQuery query, CancellationToken cancellationToken)
    {
        var transaction = await db.Set<Transaction>().Include(t => t.Tags).Include(t => t.Splits).Include(t => t.Shares).AsNoTracking().SingleOrDefaultAsync(t => t.Id == query.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return TransactionErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        return (await ToItemsAsync([transaction], today, cancellationToken))[0];
    }

    public async Task<Result<IReadOnlyList<TagView>>> Handle(GetTagsQuery query, CancellationToken cancellationToken)
    {
        var tags = await db.Set<Tag>().AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new TagView(t.Id, t.Name, db.Set<TransactionTag>().Count(l => l.TagId == t.Id)))
            .ToListAsync(cancellationToken);
        return tags;
    }

    private async Task<IQueryable<Transaction>> FilterAsync(GetTransactionsQuery query, DateOnly today, CancellationToken cancellationToken)
    {
        var q = db.Set<Transaction>().AsQueryable();
        var byDueDate = query.View is TransactionView.ToPay or TransactionView.ToReceive;
        if (query.From is { } from)
        {
            q = byDueDate ? q.Where(t => t.Date >= from) : q.Where(t => t.CompetenceDate >= from);
        }

        if (query.To is { } to)
        {
            q = byDueDate ? q.Where(t => t.Date <= to) : q.Where(t => t.CompetenceDate <= to);
        }

        if (query.CreditCardId is { } cardId)
        {
            q = q.Where(t => t.CreditCardId == cardId);
        }

        if (query.InvoiceId is { } invoiceId)
        {
            q = q.Where(t => t.CreditCardInvoiceId == invoiceId);
        }

        q = query.View switch
        {
            TransactionView.Expenses => q.Where(t => t.Type == TransactionType.Expense),
            TransactionView.Incomes => q.Where(t => t.Type == TransactionType.Income),
            TransactionView.Transfers => q.Where(t => t.Type == TransactionType.Transfer),
            TransactionView.ToPay => q.Where(t => t.Status == TransactionStatus.Pending && (t.Type == TransactionType.Expense || (t.Type == TransactionType.Transfer && t.TransferDirection == TransferDirection.Out))),
            TransactionView.ToReceive => q.Where(t => t.Status == TransactionStatus.Pending && t.Type == TransactionType.Income),
            _ => q,
        };

        q = query.Status switch
        {
            TransactionStatusFilter.Pending => q.Where(t => t.Status == TransactionStatus.Pending),
            TransactionStatusFilter.Paid => q.Where(t => t.Status == TransactionStatus.Paid),
            TransactionStatusFilter.Overdue => q.Where(t => t.Status == TransactionStatus.Pending && t.Date < today),
            TransactionStatusFilter.Canceled => q.Where(t => t.Status == TransactionStatus.Canceled),
            _ => q,
        };

        if (query.AccountId is { } accountId)
        {
            q = q.Where(t => t.AccountId == accountId);
        }

        if (query.CategoryId is { } categoryId)
        {
            // Categoria principal inclui as subcategorias.
            var ids = await db.Set<Category>().Where(c => c.Id == categoryId || c.ParentId == categoryId).Select(c => c.Id).ToListAsync(cancellationToken);
            q = q.Where(t => (t.CategoryId != null && ids.Contains(t.CategoryId.Value)) || t.Splits.Any(s => ids.Contains(s.CategoryId)));
        }

        if (query.TagId is { } tagId)
        {
            q = q.Where(t => t.Tags.Any(l => l.TagId == tagId));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = TextNormalizer.Normalize(query.Search);
            q = q.Where(t => t.DescriptionNormalized.Contains(term));
        }

        return q;
    }

    private async Task<IReadOnlyList<TransactionListItem>> ToItemsAsync(IReadOnlyList<Transaction> rows, DateOnly today, CancellationToken cancellationToken)
    {
        // Contas e categorias são poucas por workspace: dicionários evitam joins por linha.
        var accounts = await db.Set<Account>().AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);
        var categories = await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken);
        var tagIds = rows.SelectMany(r => r.Tags).Select(t => t.TagId).Distinct().ToList();
        var tags = await db.Set<Tag>().AsNoTracking().Where(t => tagIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);
        var groups = rows.Where(r => r.TransferGroupId is not null).Select(r => r.TransferGroupId!.Value).Distinct().ToList();
        var partners = groups.Count == 0
            ? []
            : await db.Set<Transaction>().AsNoTracking().Where(t => t.TransferGroupId != null && groups.Contains(t.TransferGroupId.Value))
                .Select(t => new { t.Id, t.TransferGroupId, t.AccountId })
                .ToListAsync(cancellationToken);
        var myMemberId = await support.MyMemberIdAsync(cancellationToken);
        var rowIds = rows.Select(r => r.Id).ToList();
        var attachmentCounts = await db.Set<Attachment>().AsNoTracking()
            .Where(a => rowIds.Contains(a.TransactionId))
            .GroupBy(a => a.TransactionId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var cards = rows.Any(r => r.CreditCardId is not null)
            ? await db.Set<FinancialApp.Domain.CreditCards.CreditCard>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken)
            : [];
        var planIds = rows.Where(r => r.InstallmentPlanId is not null).Select(r => r.InstallmentPlanId!.Value).Distinct().ToList();
        var plans = planIds.Count == 0
            ? []
            : await db.Set<FinancialApp.Domain.CreditCards.InstallmentPlan>().AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.InstallmentCount, cancellationToken);

        return [.. rows.Select(t =>
        {
            var category = t.CategoryId is { } cid ? categories.GetValueOrDefault(cid) : null;
            var parent = category?.ParentId is { } pid ? categories.GetValueOrDefault(pid) : null;
            var partner = t.TransferGroupId is null ? null : partners.FirstOrDefault(p => p.TransferGroupId == t.TransferGroupId && p.Id != t.Id);
            return new TransactionListItem(
                t.Id,
                t.Type,
                t.Status,
                t.IsOverdue(today),
                t.Description,
                t.Amount.Amount,
                t.SignedAmount,
                t.Date,
                t.DueDate,
                t.CompetenceDate,
                t.AccountId,
                t.AccountId is { } aid ? accounts.GetValueOrDefault(aid) : null,
                t.CategoryId,
                category?.Name,
                parent?.Name,
                category?.Color,
                t.TransferGroupId,
                partner?.AccountId is { } paid ? accounts.GetValueOrDefault(paid) : null,
                [.. t.Tags.Select(l => tags.GetValueOrDefault(l.TagId)).OfType<string>().Order()],
                t.Notes,
                t.Source,
                support.CanModify(t.CreatedByUserId, t.ResponsibleMemberId, myMemberId),
                t.CreditCardId,
                t.CreditCardId is { } cid2 ? cards.GetValueOrDefault(cid2) : null,
                t.InstallmentNumber,
                t.InstallmentPlanId is { } pid2 ? plans.GetValueOrDefault(pid2) : null,
                t.RecurringTransactionId,
                t.OccurrenceDate,
                t.Splits.Count == 0 ? null : [.. t.Splits.OrderByDescending(p => p.Amount).Select(p => new SplitPartView(p.CategoryId, categories.GetValueOrDefault(p.CategoryId)?.Name ?? "Categoria", categories.GetValueOrDefault(p.CategoryId)?.Color, p.Amount))],
                t.InstallmentPlanId,
                attachmentCounts.GetValueOrDefault(t.Id),
                t.Shares.Count == 0 ? null : [.. t.Shares.OrderByDescending(p => p.Amount).Select(p => new SharePartView(p.MemberId, p.Amount))],
                t.ResponsibleMemberId);
        })];
    }
}

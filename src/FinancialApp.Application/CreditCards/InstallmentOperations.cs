using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.CreditCards;

public enum InstallmentStage
{
    Billed,
    Current,
    Future,
    Canceled,
}

public sealed record InstallmentLineView(Guid TransactionId, int Number, decimal Amount, DateOnly ReferenceMonth, InstallmentStage Stage);

/// <summary>Compra parcelada no cartão com a situação de cada parcela: faturada, na fatura atual, futura ou cancelada.</summary>
public sealed record InstallmentPlanView(
    Guid PlanId,
    string Description,
    string CardName,
    int InstallmentCount,
    decimal Total,
    DateOnly CurrentInvoiceMonth,
    IReadOnlyList<InstallmentLineView> Lines,
    int FutureCount,
    decimal FutureTotal,
    decimal BilledTotal,
    bool IsCanceled);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetInstallmentPlanQuery(Guid PlanId) : IQuery<Result<InstallmentPlanView>>;

/// <summary>FIN-043: antecipa as <c>Count</c> últimas parcelas futuras para a fatura atual, com desconto opcional (crédito).</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record AnticipateInstallmentsCommand(Guid PlanId, int Count, decimal Discount = 0m) : ICommand<Result>;

/// <summary>FIN-043 / BR-INST-009: estorno da compra — cancela as parcelas futuras e, se pedido, credita na fatura atual o que já foi faturado.</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record RefundInstallmentPlanCommand(Guid PlanId, bool RefundBilled = false) : ICommand<Result>;

public sealed class InstallmentOperationHandlers(IAppDbContext db, InvoiceLedger ledger, TransactionSupport support, WorkspaceClock workspaceClock, IAuditService audit)
    : IQueryHandler<GetInstallmentPlanQuery, Result<InstallmentPlanView>>,
      ICommandHandler<AnticipateInstallmentsCommand, Result>,
      ICommandHandler<RefundInstallmentPlanCommand, Result>
{
    public async Task<Result<InstallmentPlanView>> Handle(GetInstallmentPlanQuery query, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(query.PlanId, tracking: false, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var (plan, card, lines, current, _) = loaded.Value;
        var views = lines.Select(l => new InstallmentLineView(l.Transaction.Id, l.Transaction.InstallmentNumber ?? 0, l.Transaction.Amount.Amount, l.ReferenceMonth, Stage(l, current))).OrderBy(l => l.Number).ToList();
        return new InstallmentPlanView(
            plan.Id, plan.Description, card.Name, plan.InstallmentCount, plan.TotalAmount.Amount, current.ReferenceMonth, views,
            views.Count(v => v.Stage == InstallmentStage.Future), views.Where(v => v.Stage == InstallmentStage.Future).Sum(v => v.Amount),
            views.Where(v => v.Stage is InstallmentStage.Billed or InstallmentStage.Current).Sum(v => v.Amount),
            plan.Status == InstallmentPlanStatus.Canceled);
    }

    public async Task<Result> Handle(AnticipateInstallmentsCommand command, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(command.PlanId, tracking: true, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        var (plan, card, lines, current, today) = loaded.Value;
        var allowed = await support.EnsureCanModifyAsync(lines[0].Transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var future = lines.Where(l => Stage(l, current) == InstallmentStage.Future).OrderByDescending(l => l.Transaction.InstallmentNumber).ToList();
        if (command.Count < 1 || command.Count > future.Count)
        {
            return CreditCardErrors.NothingToAnticipate;
        }

        var moved = future.Take(command.Count).ToList();
        var movedTotal = moved.Sum(l => l.Transaction.Amount.Amount);
        if (command.Discount < 0m || command.Discount >= movedTotal || decimal.Round(command.Discount, 2) != command.Discount)
        {
            return CreditCardErrors.InvalidDiscount;
        }

        var invoice = await ledger.GetOrOpenAsync(card, current, cancellationToken);
        foreach (var line in moved)
        {
            var anticipated = line.Transaction.AnticipateTo(invoice.Id, current.ReferenceMonth);
            if (anticipated.IsFailure)
            {
                return anticipated;
            }
        }

        if (command.Discount > 0m)
        {
            var refund = Transaction.CreateCardRefund(plan.WorkspaceId, card.Id, invoice.Id, $"Desconto na antecipação: {plan.Description}", command.Discount, today, current.ReferenceMonth, plan.CategoryId, lines[0].Transaction.ResponsibleMemberId);
            if (refund.IsFailure)
            {
                return refund;
            }

            db.Set<Transaction>().Add(refund.Value);
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry("cards.installments.anticipated", nameof(InstallmentPlan), plan.Id, new Dictionary<string, string>
        {
            ["count"] = command.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["discount"] = (command.Discount > 0m).ToString(),
        }), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(RefundInstallmentPlanCommand command, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(command.PlanId, tracking: true, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        var (plan, card, lines, current, today) = loaded.Value;
        if (plan.Status == InstallmentPlanStatus.Canceled)
        {
            return CreditCardErrors.PlanCanceled;
        }

        var allowed = await support.EnsureCanModifyAsync(lines[0].Transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        foreach (var line in lines.Where(l => Stage(l, current) == InstallmentStage.Future))
        {
            line.Transaction.Cancel();
        }

        var billed = lines.Where(l => Stage(l, current) is InstallmentStage.Billed or InstallmentStage.Current).Sum(l => l.Transaction.Amount.Amount);
        if (command.RefundBilled && billed > 0m)
        {
            var invoice = await ledger.GetOrOpenAsync(card, current, cancellationToken);
            var refund = Transaction.CreateCardRefund(plan.WorkspaceId, card.Id, invoice.Id, $"Estorno: {plan.Description}", billed, today, current.ReferenceMonth, plan.CategoryId, lines[0].Transaction.ResponsibleMemberId);
            if (refund.IsFailure)
            {
                return refund;
            }

            db.Set<Transaction>().Add(refund.Value);
        }

        plan.Cancel();
        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry("cards.installments.refunded", nameof(InstallmentPlan), plan.Id, new Dictionary<string, string> { ["refundBilled"] = command.RefundBilled.ToString() }), cancellationToken);
        return Result.Success();
    }

    private sealed record Line(Transaction Transaction, DateOnly ReferenceMonth);

    private static InstallmentStage Stage(Line line, InvoiceDates current) =>
        line.Transaction.Status == TransactionStatus.Canceled ? InstallmentStage.Canceled
        : line.ReferenceMonth > current.ReferenceMonth ? InstallmentStage.Future
        : line.ReferenceMonth == current.ReferenceMonth ? InstallmentStage.Current
        : InstallmentStage.Billed;

    private async Task<Result<(InstallmentPlan Plan, CreditCard Card, List<Line> Lines, InvoiceDates Current, DateOnly Today)>> LoadAsync(Guid planId, bool tracking, CancellationToken cancellationToken)
    {
        var plans = tracking ? db.Set<InstallmentPlan>() : db.Set<InstallmentPlan>().AsNoTracking();
        var plan = await plans.SingleOrDefaultAsync(p => p.Id == planId && p.CreditCardId != null, cancellationToken);
        if (plan is null)
        {
            return CreditCardErrors.PlanNotFound;
        }

        var card = await db.Set<CreditCard>().AsNoTracking().SingleAsync(c => c.Id == plan.CreditCardId, cancellationToken);
        var transactions = tracking ? db.Set<Transaction>() : db.Set<Transaction>().AsNoTracking();
        var installments = await transactions.Where(t => t.InstallmentPlanId == plan.Id && t.Type == TransactionType.Expense).ToListAsync(cancellationToken);
        if (installments.Count == 0)
        {
            return CreditCardErrors.PlanNotFound;
        }

        var invoiceIds = installments.Select(t => t.CreditCardInvoiceId!.Value).Distinct().ToList();
        var months = await db.Set<CreditCardInvoice>().AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.ReferenceMonth, cancellationToken);
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var current = InvoiceCycleCalculator.InvoiceFor(today, card.Cycle);
        return (plan, card, [.. installments.Select(t => new Line(t, months[t.CreditCardInvoiceId!.Value]))], current, today);
    }
}

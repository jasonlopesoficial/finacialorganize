using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Debt;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Debts;

// ---------- Leitura ----------

public sealed record DebtView(
    Guid Id,
    string Creditor,
    DebtType Type,
    decimal CurrentBalance,
    DateOnly BalanceReferenceDate,
    bool BalanceIsEstimated,
    decimal? InterestRate,
    RatePeriod? InterestRatePeriod,
    decimal? MonthlyRate,
    decimal? YearlyRate,
    decimal? CetRate,
    RatePeriod? CetPeriod,
    AmortizationSystem Amortization,
    int? TotalInstallments,
    int? RemainingInstallments,
    decimal? InstallmentAmount,
    decimal? MinimumPayment,
    decimal MonthlyPayment,
    decimal MonthlyInterestEstimate,
    int? DueDay,
    DateOnly? NextDueDate,
    bool? AllowsPrepayment,
    bool IsDelinquent,
    int DaysDelinquent,
    bool DelinquencyIsManual,
    DateOnly? DelinquentSinceOverride,
    DebtStatus Status,
    DateOnly? PaidOffOn,
    DateOnly? ProjectedPayoffMonth,
    bool NeverPaysOffWithMinimum,
    bool HasIncompleteData,
    decimal? OriginalAmount,
    Guid? PaymentAccountId,
    Guid? LinkedRecurringTransactionId,
    string? Notes);

/// <summary>FIN-055: total devido, parcelas, juros estimados, atrasos e comprometimento da renda prevista do mês.</summary>
public sealed record DebtsOverview(
    IReadOnlyList<DebtView> Active,
    IReadOnlyList<DebtView> PaidOff,
    decimal TotalBalance,
    decimal TotalMonthlyPayments,
    decimal MonthlyInterestEstimate,
    decimal ExpectedMonthlyIncome,
    decimal? CommitmentPercent,
    int DelinquentCount,
    DateOnly Today,
    bool CanManage);

public sealed record DebtPaymentView(Guid Id, DateOnly Date, decimal Amount, decimal? Principal, decimal? Interest, DebtPaymentKind Kind, Guid? TransactionId);

public sealed record DebtBalanceView(DateOnly ReferenceDate, decimal Balance, DebtBalanceSource Source, DateTimeOffset RecordedAt);

public sealed record DebtDetail(DebtView Debt, IReadOnlyList<DebtPaymentView> Payments, IReadOnlyList<DebtBalanceView> History, DateOnly Today, bool CanManage);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetDebtsQuery : IQuery<Result<DebtsOverview>>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetDebtQuery(Guid DebtId) : IQuery<Result<DebtDetail>>;

/// <summary>Conversões da dívida para o <see cref="DebtEngine"/>.</summary>
public static class DebtSnapshots
{
    private static readonly DebtEngine Engine = new();

    public static DebtSnapshot From(Debt debt) => new(
        debt.Id,
        debt.Creditor,
        debt.Type,
        debt.CurrentBalance.Amount,
        debt.MonthlyRate,
        debt.MonthlyPayment,
        debt.Amortization,
        debt.RemainingInstallments,
        debt.AllowsPrepayment ?? true);

    /// <summary>Meses até quitar pagando só a parcela ou o mínimo; <c>null</c> sem parcela ou se nunca quita.</summary>
    public static int? MinimumOnlyMonths(Debt debt, DateOnly today)
    {
        if (debt.Status != DebtStatus.Active || debt.CurrentBalance.Amount <= 0m || (debt.MonthlyPayment == 0m && debt.Amortization != AmortizationSystem.Sac))
        {
            return null;
        }

        var result = Engine.Calculate(new DebtPlanInput(debt.WorkspaceId, today, debt.CurrentBalance.Currency, [From(debt)], debt.MonthlyPayment, [], [])).Value.Baseline;
        return result.PaidOff ? result.Months : null;
    }
}

public sealed class DebtQueryHandlers(IAppDbContext db, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetDebtsQuery, Result<DebtsOverview>>,
      IQueryHandler<GetDebtQuery, Result<DebtDetail>>
{
    public async Task<Result<DebtsOverview>> Handle(GetDebtsQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var debts = await db.Set<Debt>().AsNoTracking().Include(d => d.Payments).OrderBy(d => d.Creditor).ToListAsync(cancellationToken);
        var views = debts.Select(d => ToView(d, today)).ToList();
        var active = views.Where(v => v.Status == DebtStatus.Active).ToList();

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var income = await db.Set<Transaction>()
            .Where(t => t.Type == TransactionType.Income && t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                && t.CompetenceDate >= monthStart && t.CompetenceDate <= monthEnd)
            .SumAsync(t => t.Amount.Amount, cancellationToken);
        var monthly = active.Sum(v => v.MonthlyPayment);

        return new DebtsOverview(
            active,
            [.. views.Where(v => v.Status == DebtStatus.PaidOff).OrderByDescending(v => v.PaidOffOn)],
            active.Sum(v => v.CurrentBalance),
            monthly,
            active.Sum(v => v.MonthlyInterestEstimate),
            income,
            income > 0m ? Math.Round(monthly / income * 100m, 1, MidpointRounding.AwayFromZero) : null,
            active.Count(v => v.IsDelinquent),
            today,
            CanManage());
    }

    public async Task<Result<DebtDetail>> Handle(GetDebtQuery query, CancellationToken cancellationToken)
    {
        var debt = await db.Set<Debt>().AsNoTracking().Include(d => d.Payments).Include(d => d.BalanceHistory)
            .SingleOrDefaultAsync(d => d.Id == query.DebtId, cancellationToken);
        if (debt is null)
        {
            return DebtErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        return new DebtDetail(
            ToView(debt, today),
            [.. debt.Payments.OrderByDescending(p => p.Date).Select(p => new DebtPaymentView(p.Id, p.Date, p.Amount, p.Principal, p.Interest, p.Kind, p.TransactionId))],
            [.. debt.BalanceHistory.OrderByDescending(h => h.RecordedAt).ThenByDescending(h => h.Id).Select(h => new DebtBalanceView(h.ReferenceDate, h.Balance, h.Source, h.RecordedAt))],
            today,
            CanManage());
    }

    internal static DebtView ToView(Debt debt, DateOnly today)
    {
        var delinquency = debt.DelinquencyOn(today);
        var monthlyRate = debt.MonthlyRate;
        var interest = monthlyRate is { } rate && debt.Status == DebtStatus.Active ? Math.Round(debt.CurrentBalance.Amount * rate, 2, MidpointRounding.AwayFromZero) : 0m;
        var months = DebtSnapshots.MinimumOnlyMonths(debt, today);
        // A simulação começa no mês do próximo vencimento em aberto (parcela do mês já paga não conta de novo).
        var firstDue = debt.Status == DebtStatus.Active ? debt.NextDueDate : null;
        var startMonth = firstDue is { } due && due > today ? new DateOnly(due.Year, due.Month, 1) : new DateOnly(today.Year, today.Month, 1);
        return new DebtView(
            debt.Id,
            debt.Creditor,
            debt.Type,
            debt.CurrentBalance.Amount,
            debt.BalanceReferenceDate,
            debt.BalanceIsEstimated,
            debt.InterestRate,
            debt.InterestRatePeriod,
            monthlyRate,
            debt.Rate?.ToYearly().StorageValue,
            debt.CetRate,
            debt.CetPeriod,
            debt.Amortization,
            debt.TotalInstallments,
            debt.RemainingInstallments,
            debt.InstallmentAmount,
            debt.MinimumPayment,
            debt.MonthlyPayment,
            interest,
            debt.DueDay,
            debt.Status == DebtStatus.Active ? debt.NextDueDate : null,
            debt.AllowsPrepayment,
            delinquency.IsDelinquent,
            delinquency.DaysDelinquent,
            delinquency.IsManual,
            debt.DelinquentSinceOverride,
            debt.Status,
            debt.PaidOffOn,
            months is { } m ? startMonth.AddMonths(m - 1) : null,
            debt.Status == DebtStatus.Active && debt.MonthlyPayment > 0m && months is null,
            debt.HasIncompleteData,
            debt.OriginalAmount,
            debt.PaymentAccountId,
            debt.LinkedRecurringTransactionId,
            debt.Notes);
    }

    private bool CanManage() => membership.Role is { } role && RolePermissions.Allows(role, Permission.DebtsManage);
}

// ---------- Escrita ----------

/// <summary>Campos do formulário. Taxas em <b>percentual</b> (2,99 = 2,99%), convertidas para fração no domínio.</summary>
public sealed record DebtFields(
    string Creditor,
    DebtType Type,
    decimal? InterestRatePercent,
    RatePeriod? InterestRatePeriod,
    AmortizationSystem Amortization,
    decimal? InstallmentAmount,
    decimal? MinimumPayment,
    int? DueDay,
    int? TotalInstallments = null,
    int? RemainingInstallments = null,
    decimal? CetPercent = null,
    RatePeriod? CetPeriod = null,
    bool? AllowsPrepayment = true,
    decimal? OriginalAmount = null,
    Guid? PaymentAccountId = null,
    Guid? LinkedRecurringTransactionId = null,
    string? Notes = null)
{
    internal DebtTerms ToTerms() => new(
        Creditor,
        Type,
        InterestRatePercent is { } rate ? Rate.FromPercent(rate, InterestRatePeriod ?? RatePeriod.Monthly) : null,
        CetPercent is { } cet ? Rate.FromPercent(cet, CetPeriod ?? RatePeriod.Monthly) : null,
        Amortization,
        TotalInstallments,
        RemainingInstallments,
        InstallmentAmount,
        MinimumPayment,
        DueDay,
        AllowsPrepayment,
        OriginalAmount,
        PaymentAccountId,
        LinkedRecurringTransactionId,
        Notes);
}

/// <summary>FIN-053. Sem data, o saldo vale para hoje.</summary>
[RequiresPermission(Permission.DebtsManage)]
public sealed record CreateDebtCommand(DebtFields Fields, decimal CurrentBalance, DateOnly? BalanceReferenceDate = null) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.DebtsManage)]
public sealed record UpdateDebtCommand(Guid DebtId, DebtFields Fields) : ICommand<Result>;

/// <summary>BR-DEBT-007: novo saldo pelo extrato.</summary>
[RequiresPermission(Permission.DebtsManage)]
public sealed record UpdateDebtBalanceCommand(Guid DebtId, decimal Balance, DateOnly? ReferenceDate = null) : ICommand<Result>;

/// <summary>BR-DEBT-005: atraso informado manualmente (ou <c>null</c> para voltar ao cálculo automático).</summary>
[RequiresPermission(Permission.DebtsManage)]
public sealed record SetDebtDelinquencyCommand(Guid DebtId, DateOnly? DelinquentSince) : ICommand<Result>;

/// <summary>
/// FIN-054. Com conta, gera também a despesa paga na conta (categoria da família "Dívidas" por padrão), vinculada ao pagamento.
/// </summary>
[RequiresPermission(Permission.DebtsManage)]
public sealed record RegisterDebtPaymentCommand(
    Guid DebtId,
    DateOnly Date,
    decimal Amount,
    decimal? Principal = null,
    decimal? Interest = null,
    DebtPaymentKind Kind = DebtPaymentKind.Regular,
    Guid? AccountId = null,
    Guid? CategoryId = null) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.DebtsManage)]
public sealed record DeleteDebtPaymentCommand(Guid DebtId, Guid PaymentId) : ICommand<Result>;

[RequiresPermission(Permission.DebtsManage)]
public sealed record DeleteDebtCommand(Guid DebtId) : ICommand<Result>;

public sealed class DebtFieldsValidator : AbstractValidator<DebtFields>
{
    public DebtFieldsValidator()
    {
        RuleFor(x => x.Creditor).NotEmpty().WithMessage("Informe o credor.").MaximumLength(Debt.CreditorMaxLength);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Amortization).IsInEnum();
        RuleFor(x => x.InterestRatePercent).InclusiveBetween(0m, 1000m).When(x => x.InterestRatePercent is not null).WithMessage("Taxa de 0% a 1.000%.");
        RuleFor(x => x.CetPercent).InclusiveBetween(0m, 1000m).When(x => x.CetPercent is not null).WithMessage("CET de 0% a 1.000%.");
        RuleFor(x => x.InstallmentAmount).GreaterThan(0m).When(x => x.InstallmentAmount is not null).WithMessage("A parcela precisa ser maior que zero.");
        RuleFor(x => x.MinimumPayment).GreaterThanOrEqualTo(0m).When(x => x.MinimumPayment is not null).WithMessage("O mínimo não pode ser negativo.");
        RuleFor(x => x.DueDay).InclusiveBetween(1, 31).When(x => x.DueDay is not null).WithMessage("Dia de vencimento de 1 a 31.");
        RuleFor(x => x.RemainingInstallments).LessThanOrEqualTo(x => x.TotalInstallments).When(x => x.TotalInstallments is not null && x.RemainingInstallments is not null).WithMessage("As parcelas restantes não podem passar do total.");
        RuleFor(x => x.Notes).MaximumLength(Debt.NotesMaxLength);
    }
}

public sealed class CreateDebtValidator : AbstractValidator<CreateDebtCommand>
{
    public CreateDebtValidator()
    {
        RuleFor(x => x.Fields).SetValidator(new DebtFieldsValidator());
        RuleFor(x => x.CurrentBalance).GreaterThan(0m).WithMessage("Informe o saldo devedor atual.");
    }
}

public sealed class UpdateDebtValidator : AbstractValidator<UpdateDebtCommand>
{
    public UpdateDebtValidator() => RuleFor(x => x.Fields).SetValidator(new DebtFieldsValidator());
}

public sealed class RegisterDebtPaymentValidator : AbstractValidator<RegisterDebtPaymentCommand>
{
    public RegisterDebtPaymentValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Informe o valor pago.");
        RuleFor(x => x.Principal).GreaterThanOrEqualTo(0m).When(x => x.Principal is not null);
        RuleFor(x => x.Interest).GreaterThanOrEqualTo(0m).When(x => x.Interest is not null);
        RuleFor(x => x.Kind).IsInEnum();
    }
}

public sealed class DebtCommandHandlers(IAppDbContext db, ITenantContext tenant, IAuditService audit, TimeProvider clock, WorkspaceClock workspaceClock, TransactionSupport support)
    : ICommandHandler<CreateDebtCommand, Result<Guid>>,
      ICommandHandler<UpdateDebtCommand, Result>,
      ICommandHandler<UpdateDebtBalanceCommand, Result>,
      ICommandHandler<SetDebtDelinquencyCommand, Result>,
      ICommandHandler<RegisterDebtPaymentCommand, Result<Guid>>,
      ICommandHandler<DeleteDebtPaymentCommand, Result>,
      ICommandHandler<DeleteDebtCommand, Result>
{
    private const string Entity = nameof(Debt);

    public async Task<Result<Guid>> Handle(CreateDebtCommand command, CancellationToken cancellationToken)
    {
        var links = await EnsureLinksAsync(command.Fields, cancellationToken);
        if (links.IsFailure)
        {
            return links.Error;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var created = Debt.Create(tenant.WorkspaceId, command.Fields.ToTerms(), command.CurrentBalance, command.BalanceReferenceDate ?? today, clock.GetUtcNow());
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<Debt>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("debts.debt.created", Entity, created.Value.Id, new Dictionary<string, string> { ["type"] = command.Fields.Type.ToString() }), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(UpdateDebtCommand command, CancellationToken cancellationToken)
    {
        var links = await EnsureLinksAsync(command.Fields, cancellationToken);
        return links.IsFailure ? links : await ChangeAsync(command.DebtId, d => d.Update(command.Fields.ToTerms()), "debts.debt.updated", cancellationToken);
    }

    public async Task<Result> Handle(UpdateDebtBalanceCommand command, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        if (command.ReferenceDate > today)
        {
            return DebtErrors.FutureDate;
        }

        var now = clock.GetUtcNow();
        return await ChangeAsync(command.DebtId, d => d.UpdateBalance(command.Balance, command.ReferenceDate ?? today, now), "debts.debt.balance-updated", cancellationToken);
    }

    public Task<Result> Handle(SetDebtDelinquencyCommand command, CancellationToken cancellationToken) =>
        ChangeAsync(
            command.DebtId,
            d =>
            {
                d.SetDelinquentSince(command.DelinquentSince);
                return Result.Success();
            },
            "debts.debt.delinquency-set",
            cancellationToken);

    public async Task<Result<Guid>> Handle(RegisterDebtPaymentCommand command, CancellationToken cancellationToken)
    {
        var debt = await db.Set<Debt>().Include(d => d.Payments).Include(d => d.BalanceHistory).SingleOrDefaultAsync(d => d.Id == command.DebtId, cancellationToken);
        if (debt is null)
        {
            return DebtErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        if (command.Date > today)
        {
            return DebtErrors.FutureDate;
        }

        Transaction? expense = null;
        if (command.AccountId is { } accountId)
        {
            var created = await CreateExpenseAsync(debt, command, accountId, cancellationToken);
            if (created.IsFailure)
            {
                return created.Error;
            }

            expense = created.Value;
            db.Set<Transaction>().Add(expense);
        }

        var payment = debt.RegisterPayment(command.Date, command.Amount, command.Principal, command.Interest, command.Kind, expense?.Id, clock.GetUtcNow());
        if (payment.IsFailure)
        {
            return payment.Error;
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await audit.RecordAsync(new AuditEntry("debts.payment.registered", Entity, debt.Id, new Dictionary<string, string> { ["paymentId"] = payment.Value.Id.ToString(), ["paidOff"] = (debt.Status == DebtStatus.PaidOff).ToString() }), cancellationToken);
        return payment.Value.Id;
    }

    public async Task<Result> Handle(DeleteDebtPaymentCommand command, CancellationToken cancellationToken)
    {
        var debt = await db.Set<Debt>().Include(d => d.Payments).Include(d => d.BalanceHistory).SingleOrDefaultAsync(d => d.Id == command.DebtId, cancellationToken);
        if (debt is null)
        {
            return DebtErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var removed = debt.RemovePayment(command.PaymentId, today, now);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        // A despesa gerada pelo pagamento sai junto (ela representava este pagamento).
        if (removed.Value.TransactionId is { } transactionId && await db.Set<Transaction>().SingleOrDefaultAsync(t => t.Id == transactionId, cancellationToken) is { } expense)
        {
            expense.MarkDeleted(now);
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry("debts.payment.deleted", Entity, debt.Id, new Dictionary<string, string> { ["paymentId"] = command.PaymentId.ToString() }), cancellationToken);
        return Result.Success();
    }

    public Task<Result> Handle(DeleteDebtCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return ChangeAsync(
            command.DebtId,
            d =>
            {
                d.MarkDeleted(now);
                return Result.Success();
            },
            "debts.debt.deleted",
            cancellationToken);
    }

    private async Task<Result<Transaction>> CreateExpenseAsync(Debt debt, RegisterDebtPaymentCommand command, Guid accountId, CancellationToken cancellationToken)
    {
        var account = await support.EnsureAccountAsync(accountId, cancellationToken);
        if (account.IsFailure)
        {
            return account.Error;
        }

        var categoryId = command.CategoryId ?? await DefaultCategoryAsync(debt.Type, cancellationToken);
        if (categoryId is null)
        {
            return TransactionErrors.CategoryNotFound;
        }

        var category = await support.EnsureCategoryAsync(categoryId.Value, TransactionType.Expense, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        var responsible = await support.MyMemberIdAsync(cancellationToken);
        return Transaction.CreateEntry(tenant.WorkspaceId, TransactionType.Expense, $"Pagamento: {debt.Creditor}", command.Amount, command.Date, null, TransactionStatus.Paid, accountId, categoryId.Value, responsible, null);
    }

    private async Task<Guid?> DefaultCategoryAsync(DebtType type, CancellationToken cancellationToken)
    {
        var key = type switch
        {
            DebtType.Overdraft => "expense.dividas.cheque_especial",
            DebtType.VehicleFinancing or DebtType.RealEstateFinancing => "expense.dividas.financiamentos",
            DebtType.Personal or DebtType.Tax or DebtType.Other or DebtType.CreditCard => "expense.dividas.acordos_e_renegociacoes",
            _ => "expense.dividas.emprestimos",
        };
        return await db.Set<Category>().Where(c => c.SystemKey == key && !c.Archived).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken)
            ?? await db.Set<Category>().Where(c => c.SystemKey == "expense.dividas" && !c.Archived).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<Result> EnsureLinksAsync(DebtFields fields, CancellationToken cancellationToken)
    {
        if (fields.PaymentAccountId is { } accountId && !await db.Set<Account>().AnyAsync(a => a.Id == accountId && a.Status == AccountStatus.Active, cancellationToken))
        {
            return TransactionErrors.AccountNotFound;
        }

        if (fields.LinkedRecurringTransactionId is { } recurringId
            && !await db.Set<RecurringTransaction>().AnyAsync(r => r.Id == recurringId && r.Type == TransactionType.Expense, cancellationToken))
        {
            return DebtErrors.RecurringNotFound;
        }

        return Result.Success();
    }

    private async Task<Result> ChangeAsync(Guid id, Func<Debt, Result> change, string action, CancellationToken cancellationToken)
    {
        var debt = await db.Set<Debt>().Include(d => d.Payments).Include(d => d.BalanceHistory).SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (debt is null)
        {
            return DebtErrors.NotFound;
        }

        var result = change(debt);
        if (result.IsFailure)
        {
            return result;
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry(action, Entity, debt.Id), cancellationToken);
        return Result.Success();
    }
}

// ---------- Simulação (FIN-057, FIN-058) ----------

public sealed record DebtPayoffView(Guid DebtId, string Creditor, int MonthIndex, DateOnly Month, decimal ReleasedPayment);

public sealed record DebtScenarioView(
    DebtStrategyKind Strategy,
    string Label,
    bool PaidOff,
    int Months,
    DateOnly? DebtFreeMonth,
    decimal TotalPaid,
    decimal TotalInterest,
    decimal InterestSavedVsMinimum,
    int MonthsSavedVsMinimum,
    decimal UnallocatedAmount,
    IReadOnlyList<string> Order,
    IReadOnlyList<DebtPayoffView> Payoffs,
    IReadOnlyList<decimal> TotalBalanceByMonth,
    IReadOnlyList<decimal> PaidByMonth);

public sealed record DebtComparisonView(
    decimal MonthlyBudget,
    IReadOnlyList<DebtScenarioView> Scenarios,
    DebtStrategyKind? LowestInterest,
    DebtStrategyKind? FirstPayoffSoonest,
    IReadOnlyList<string> Warnings,
    bool HasCriticalWarning);

public sealed record PlannedDebtView(Guid Id, string Creditor, decimal Balance, decimal? MonthlyRate, decimal MinimumPayment, bool RateUnknown, bool AllowsPrepayment);

/// <summary><c>Base</c> usa o valor mensal informado; <c>WithExtra</c> repete com o extra mensal (FIN-058), quando houver.</summary>
public sealed record DebtPlanView(
    DateOnly StartMonth,
    IReadOnlyList<PlannedDebtView> Debts,
    decimal TotalBalance,
    decimal TotalMinimums,
    DebtComparisonView Base,
    DebtComparisonView? WithExtra,
    decimal ExtraMonthly,
    IReadOnlyList<string> Assumptions,
    string EngineVersion,
    bool CanSave = false);

/// <summary>
/// Compara só mínimos, Avalanche, Bola de neve e Liberação de fluxo; com <c>CustomOrder</c>, também a ordem escolhida
/// (FIN-060). Sem valor mensal, usa a soma dos mínimos. Aporte pontual opcional (bônus) entra no mês informado.
/// </summary>
[RequiresPermission(Permission.SimulationsRun)]
public sealed record GetDebtPlanQuery(decimal? MonthlyBudget = null, decimal ExtraMonthly = 0m, DateOnly? LumpSumMonth = null, decimal? LumpSumAmount = null, IReadOnlyList<Guid>? CustomOrder = null) : IQuery<Result<DebtPlanView>>;

public sealed class DebtPlanQueryHandler(IAppDbContext db, WorkspaceClock workspaceClock, FinancialApp.Application.Onboarding.DiagnosisService diagnosis, CurrentMembership membership) : IQueryHandler<GetDebtPlanQuery, Result<DebtPlanView>>
{
    private static readonly DebtEngine Engine = new();
    private static readonly DebtStrategyKind[] Strategies = [DebtStrategyKind.Avalanche, DebtStrategyKind.Snowball, DebtStrategyKind.CashFlowRelease];

    public async Task<Result<DebtPlanView>> Handle(GetDebtPlanQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var debts = await db.Set<Debt>().AsNoTracking().Where(d => d.Status == DebtStatus.Active).OrderBy(d => d.Creditor).ToListAsync(cancellationToken);
        var snapshots = debts.Where(d => d.CurrentBalance.Amount > 0m).Select(DebtSnapshots.From).ToList();
        if (snapshots.Count == 0)
        {
            return DebtErrors.NoDebtsToPlan;
        }

        // Começa no mês do primeiro vencimento em aberto: parcela do mês já paga não é simulada de novo.
        var firstDue = debts.Where(d => d.CurrentBalance.Amount > 0m).Select(d => d.NextDueDate ?? today).Min();
        var asOf = firstDue > today ? firstDue : today;

        if (query.MonthlyBudget is <= 0m || query.ExtraMonthly < 0m || query.LumpSumAmount is < 0m)
        {
            return DebtErrors.InvalidBudget;
        }

        LumpSumContribution[] lumpSums = query.LumpSumMonth is { } month && query.LumpSumAmount is > 0m
            ? [new LumpSumContribution(new DateOnly(month.Year, month.Month, 1), query.LumpSumAmount.Value, "Aporte pontual")]
            : [];
        var custom = query.CustomOrder is { Count: > 0 } order ? order : null;
        var minimums = Engine.Calculate(Input(asOf, snapshots, decimal.MaxValue / 4, lumpSums, null)).Value.TotalMinimums;
        var budget = query.MonthlyBudget ?? Math.Max(minimums, 0.01m);
        var baseResult = Engine.Calculate(Input(asOf, snapshots, budget, lumpSums, custom));
        var withExtra = query.ExtraMonthly > 0m ? Engine.Calculate(Input(asOf, snapshots, budget + query.ExtraMonthly, lumpSums, custom)) : null;

        // NO_SAFETY_MARGIN (docs/15 §5.4): o valor para dívidas consome toda a sobra do mês (renda − essenciais − cartão).
        var monthly = await diagnosis.BuildAsync(today, cancellationToken);
        var room = monthly.MonthlyIncome - monthly.EssentialExpenses - monthly.CardMonthlyBill;
        var baseView = WithSafetyMargin(ToView(budget, baseResult), monthly.MonthlyIncome, room);
        var extraView = withExtra is null ? null : WithSafetyMargin(ToView(budget + query.ExtraMonthly, withExtra), monthly.MonthlyIncome, room);

        return new DebtPlanView(
            new DateOnly(asOf.Year, asOf.Month, 1),
            [.. snapshots.Select(s => new PlannedDebtView(s.DebtId, s.Name, s.Balance, s.MonthlyRate, s.MinimumPayment, s.MonthlyRate is null, s.AllowsPrepayment))],
            snapshots.Sum(s => s.Balance),
            minimums,
            baseView,
            extraView,
            query.ExtraMonthly,
            [.. baseResult.Assumptions.Select(a => a.Description)],
            baseResult.Version.ToString(),
            membership.Role is { } role && RolePermissions.Allows(role, Permission.DebtsManage));
    }

    private static DebtComparisonView WithSafetyMargin(DebtComparisonView view, decimal income, decimal room)
    {
        if (income <= 0m || view.MonthlyBudget < room)
        {
            return view;
        }

        var text = $"Esse valor usa toda a sobra do mês ({room.ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}, renda menos essenciais e cartão): não sobra margem para imprevistos. A escolha é sua.";
        return view with { Warnings = [.. view.Warnings, text] };
    }

    private static DebtPlanInput Input(DateOnly today, IReadOnlyList<DebtSnapshot> debts, decimal budget, IReadOnlyList<LumpSumContribution> lumpSums, IReadOnlyList<Guid>? customOrder) =>
        new(Guid.Empty, today, Money.DefaultCurrency, debts, budget, customOrder is null ? Strategies : [.. Strategies, DebtStrategyKind.Custom], lumpSums, CustomOrder: customOrder);

    private static DebtComparisonView ToView(decimal budget, FinancialApp.Domain.Engines.EngineResult<DebtComparison> result)
    {
        var names = result.Value.Scenarios.SelectMany(s => s.Payoffs).GroupBy(p => p.DebtId).ToDictionary(g => g.Key, g => g.First().Name);
        return new DebtComparisonView(
            budget,
            [.. result.Value.Scenarios.Select(s => new DebtScenarioView(
                s.Strategy,
                DebtEngine.Label(s.Strategy),
                s.PaidOff,
                s.Months,
                s.DebtFreeMonth,
                s.TotalPaid,
                s.TotalInterest,
                s.InterestSavedVsMinimum,
                s.MonthsSavedVsMinimum,
                s.UnallocatedAmount,
                [.. s.PriorityOrder.Select(id => names.GetValueOrDefault(id, "?"))],
                [.. s.Payoffs.Select(p => new DebtPayoffView(p.DebtId, p.Name, p.MonthIndex, p.Month, p.ReleasedPayment))],
                [.. s.Schedule.Select(m => m.TotalBalance)],
                [.. s.Schedule.Select(m => m.Paid)]))],
            result.Value.LowestInterest,
            result.Value.FirstPayoffSoonest,
            [.. result.Warnings.Select(w => w.Message)],
            result.Warnings.Any(w => w.Severity == FinancialApp.Domain.Engines.WarningSeverity.Critical));
    }
}

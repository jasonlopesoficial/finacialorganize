using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Debts;

public enum DebtPaymentKind
{
    Regular,
    Extra,
    Settlement,
}

public enum DebtBalanceSource
{
    Creation,
    ManualUpdate,
    Payment,
    PaymentRemoved,
}

/// <summary>Dados editáveis da dívida (BR-DEBT-002). Taxas como fração com periodicidade (BR-DEBT-003).</summary>
public sealed record DebtTerms(
    string Creditor,
    DebtType Type,
    Rate? InterestRate,
    Rate? Cet,
    AmortizationSystem Amortization,
    int? TotalInstallments,
    int? RemainingInstallments,
    decimal? InstallmentAmount,
    decimal? MinimumPayment,
    int? DueDay,
    bool? AllowsPrepayment,
    decimal? OriginalAmount,
    Guid? PaymentAccountId,
    Guid? LinkedRecurringTransactionId,
    string? Notes);

/// <summary>Situação de atraso <b>derivada</b> (BR-DEBT-005): nunca persistida.</summary>
public sealed record DebtDelinquency(bool IsDelinquent, int DaysDelinquent, DateOnly? OldestUnpaidDueDate, bool IsManual);

/// <summary>
/// Dívida do workspace (docs/15 §1, BR-DEBT-001..009). O saldo informado é a fonte de verdade das simulações; pagamentos
/// reduzem pelo principal (ou pelo valor, ficando "estimado"); quitada quando o saldo chega a R$ 0,01 ou menos.
/// </summary>
public sealed class Debt : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int CreditorMaxLength = 100;
    public const int NotesMaxLength = 2000;
    public const decimal MaxAmount = 999_999_999m;
    public const decimal MaxRate = 10m;
    public const decimal PaidOffThreshold = 0.01m;

    private readonly List<DebtPayment> _payments = [];
    private readonly List<DebtBalanceRecord> _balanceHistory = [];

    private Debt()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Creditor { get; private set; } = string.Empty;

    public DebtType Type { get; private set; }

    public decimal? OriginalAmount { get; private set; }

    public Money CurrentBalance { get; private set; } = Money.Zero();

    public DateOnly BalanceReferenceDate { get; private set; }

    public bool BalanceIsEstimated { get; private set; }

    public decimal? InterestRate { get; private set; }

    public RatePeriod? InterestRatePeriod { get; private set; }

    public decimal? CetRate { get; private set; }

    public RatePeriod? CetPeriod { get; private set; }

    public AmortizationSystem Amortization { get; private set; }

    public int? TotalInstallments { get; private set; }

    public int? RemainingInstallments { get; private set; }

    public decimal? InstallmentAmount { get; private set; }

    public decimal? MinimumPayment { get; private set; }

    public int? DueDay { get; private set; }

    public bool? AllowsPrepayment { get; private set; }

    public DateOnly? DelinquentSinceOverride { get; private set; }

    public Guid? PaymentAccountId { get; private set; }

    public Guid? LinkedRecurringTransactionId { get; private set; }

    public DebtStatus Status { get; private set; }

    public DateOnly? PaidOffOn { get; private set; }

    public string? Notes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public IReadOnlyList<DebtPayment> Payments => _payments.AsReadOnly();

    public IReadOnlyList<DebtBalanceRecord> BalanceHistory => _balanceHistory.AsReadOnly();

    public Rate? Rate => InterestRate is { } value && InterestRatePeriod is { } period ? new Rate(value, period) : null;

    public Rate? Cet => CetRate is { } value && CetPeriod is { } period ? new Rate(value, period) : null;

    /// <summary>Taxa mensal para simulação, quando informada.</summary>
    public decimal? MonthlyRate => Rate?.ToMonthly().StorageValue;

    /// <summary>Quanto sai por mês: parcela contratada ou, sem ela, o mínimo.</summary>
    public decimal MonthlyPayment => InstallmentAmount ?? MinimumPayment ?? 0m;

    public bool HasIncompleteData => InterestRate is null || MonthlyPayment == 0m;

    public static Result<Debt> Create(Guid workspaceId, DebtTerms terms, decimal currentBalance, DateOnly balanceReferenceDate, DateTimeOffset now)
    {
        var debt = new Debt { WorkspaceId = Guard.NotEmpty(workspaceId), Status = DebtStatus.Active };
        var applied = debt.Update(terms);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        if (currentBalance <= 0m || currentBalance > MaxAmount || decimal.Round(currentBalance, 2) != currentBalance)
        {
            return DebtErrors.InvalidBalance;
        }

        debt.CurrentBalance = Money.Of(currentBalance);
        debt.BalanceReferenceDate = balanceReferenceDate;
        debt._balanceHistory.Add(new DebtBalanceRecord(debt.WorkspaceId, debt.Id, balanceReferenceDate, currentBalance, DebtBalanceSource.Creation, now));
        return debt;
    }

    public Result Update(DebtTerms terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var creditor = TextNormalizer.CollapseSpaces(terms.Creditor);
        if (creditor.Length is < 1 or > CreditorMaxLength)
        {
            return DebtErrors.InvalidCreditor;
        }

        if (!Enum.IsDefined(terms.Type) || !Enum.IsDefined(terms.Amortization))
        {
            return DebtErrors.InvalidType;
        }

        if (terms.InterestRate is { } rate && (rate.Value < 0m || rate.Value > MaxRate)
            || terms.Cet is { } cet && (cet.Value < 0m || cet.Value > MaxRate))
        {
            return DebtErrors.InvalidRate;
        }

        if (terms.TotalInstallments is < 1 or > 600 || terms.RemainingInstallments is < 0 or > 600
            || terms.TotalInstallments is { } total && terms.RemainingInstallments is { } remaining && remaining > total)
        {
            return DebtErrors.InvalidInstallments;
        }

        if (!IsAmount(terms.InstallmentAmount, allowZero: false) || !IsAmount(terms.MinimumPayment, allowZero: true) || !IsAmount(terms.OriginalAmount, allowZero: false))
        {
            return DebtErrors.InvalidAmount;
        }

        if (terms.DueDay is < 1 or > 31)
        {
            return DebtErrors.InvalidDueDay;
        }

        var notes = string.IsNullOrWhiteSpace(terms.Notes) ? null : terms.Notes.Trim();
        if (notes?.Length > NotesMaxLength)
        {
            return DebtErrors.InvalidNotes;
        }

        Creditor = creditor;
        Type = terms.Type;
        InterestRate = terms.InterestRate?.StorageValue;
        InterestRatePeriod = terms.InterestRate?.Period;
        CetRate = terms.Cet?.StorageValue;
        CetPeriod = terms.Cet?.Period;
        Amortization = terms.Amortization;
        TotalInstallments = terms.TotalInstallments;
        RemainingInstallments = terms.RemainingInstallments;
        InstallmentAmount = terms.InstallmentAmount;
        MinimumPayment = terms.MinimumPayment;
        DueDay = terms.DueDay;
        AllowsPrepayment = terms.AllowsPrepayment;
        OriginalAmount = terms.OriginalAmount;
        PaymentAccountId = terms.PaymentAccountId;
        LinkedRecurringTransactionId = terms.LinkedRecurringTransactionId;
        Notes = notes;
        return Result.Success();
    }

    /// <summary>BR-DEBT-007: atualização manual do saldo (ex.: pelo extrato) reinicia a referência e o histórico.</summary>
    public Result UpdateBalance(decimal balance, DateOnly referenceDate, DateTimeOffset now)
    {
        if (balance < 0m || balance > MaxAmount || decimal.Round(balance, 2) != balance)
        {
            return DebtErrors.InvalidBalance;
        }

        CurrentBalance = Money.Of(balance);
        BalanceReferenceDate = referenceDate;
        BalanceIsEstimated = false;
        _balanceHistory.Add(new DebtBalanceRecord(WorkspaceId, Id, referenceDate, balance, DebtBalanceSource.ManualUpdate, now));
        RefreshStatus(referenceDate, now);
        return Result.Success();
    }

    /// <summary>
    /// BR-DEBT-006 e FIN-054: com principal informado o saldo cai pelo principal; sem ele, pelo valor pago e o saldo
    /// passa a "estimado". Parcela regular consome uma parcela restante.
    /// </summary>
    public Result<DebtPayment> RegisterPayment(DateOnly date, decimal amount, decimal? principal, decimal? interest, DebtPaymentKind kind, Guid? transactionId, DateTimeOffset now)
    {
        if (Status == DebtStatus.PaidOff)
        {
            return DebtErrors.AlreadyPaidOff;
        }

        if (amount <= 0m || amount > MaxAmount || decimal.Round(amount, 2) != amount || !Enum.IsDefined(kind))
        {
            return DebtErrors.InvalidAmount;
        }

        if (principal is < 0m || interest is < 0m || principal is { } p && decimal.Round(p, 2) != p || interest is { } i && decimal.Round(i, 2) != i)
        {
            return DebtErrors.InvalidAmount;
        }

        // Com principal, principal + juros = valor pago; só com juros, o principal é o restante.
        if (principal is not null && principal + (interest ?? 0m) != amount || principal is null && interest > amount)
        {
            return DebtErrors.PaymentSplitMismatch;
        }

        var effectivePrincipal = principal ?? (interest is { } onlyInterest ? amount - onlyInterest : null);
        var reduction = Math.Min(effectivePrincipal ?? amount, CurrentBalance.Amount);
        var payment = new DebtPayment(WorkspaceId, Id, date, amount, effectivePrincipal, interest, kind, transactionId, reduction);
        _payments.Add(payment);
        CurrentBalance = Money.Of(CurrentBalance.Amount - reduction);
        BalanceIsEstimated |= effectivePrincipal is null;
        if (kind == DebtPaymentKind.Regular && RemainingInstallments is > 0)
        {
            RemainingInstallments--;
        }

        _balanceHistory.Add(new DebtBalanceRecord(WorkspaceId, Id, date, CurrentBalance.Amount, DebtBalanceSource.Payment, now));
        RefreshStatus(date, now);
        return payment;
    }

    /// <summary>Desfaz um pagamento lançado por engano: devolve o que ele reduziu do saldo.</summary>
    public Result<DebtPayment> RemovePayment(Guid paymentId, DateOnly today, DateTimeOffset now)
    {
        var payment = _payments.SingleOrDefault(p => p.Id == paymentId);
        if (payment is null)
        {
            return DebtErrors.PaymentNotFound;
        }

        _payments.Remove(payment);
        CurrentBalance = Money.Of(CurrentBalance.Amount + payment.BalanceReduction);
        if (payment.Kind == DebtPaymentKind.Regular && RemainingInstallments is { } remaining && (TotalInstallments is null || remaining < TotalInstallments))
        {
            RemainingInstallments = remaining + 1;
        }

        _balanceHistory.Add(new DebtBalanceRecord(WorkspaceId, Id, today, CurrentBalance.Amount, DebtBalanceSource.PaymentRemoved, now));
        if (Status == DebtStatus.PaidOff && CurrentBalance.Amount > PaidOffThreshold)
        {
            Status = DebtStatus.Active;
            PaidOffOn = null;
        }

        return payment;
    }

    /// <summary>BR-DEBT-005: override manual (ex.: dívida já negativada sem parcelas registradas).</summary>
    public void SetDelinquentSince(DateOnly? since) => DelinquentSinceOverride = since;

    /// <summary>
    /// Vencimentos mensais no <see cref="DueDay"/> depois da data de referência do saldo. Cada pagamento regular ou de
    /// quitação após a referência cobre o vencimento mais antigo em aberto (inclusive o pago no próprio dia da referência).
    /// </summary>
    public DateOnly? NextDueDate => DueDayAt(PaymentsSinceReference + 1);

    public DebtDelinquency DelinquencyOn(DateOnly today)
    {
        if (Status != DebtStatus.Active)
        {
            return new DebtDelinquency(false, 0, null, false);
        }

        if (DelinquentSinceOverride is { } since && since < today)
        {
            return new DebtDelinquency(true, today.DayNumber - since.DayNumber, since, true);
        }

        if (MonthlyPayment == 0m || NextDueDate is not { } due || due >= today)
        {
            return new DebtDelinquency(false, 0, null, false);
        }

        return new DebtDelinquency(true, today.DayNumber - due.DayNumber, due, false);
    }

    /// <summary>Vencimentos ainda não pagos a partir do mais antigo em aberto, até <paramref name="until"/>.</summary>
    public IEnumerable<DateOnly> UnpaidDueDates(DateOnly until)
    {
        if (Status != DebtStatus.Active || MonthlyPayment == 0m || DueDay is null)
        {
            yield break;
        }

        var limit = RemainingInstallments ?? int.MaxValue;
        for (var k = PaymentsSinceReference + 1; limit > 0; k++, limit--)
        {
            var due = DueDayAt(k)!.Value;
            if (due > until)
            {
                yield break;
            }

            yield return due;
        }
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }

    private int PaymentsSinceReference => _payments.Count(p => p.Kind != DebtPaymentKind.Extra && p.Date >= BalanceReferenceDate);

    private DateOnly? DueDayAt(int k)
    {
        if (DueDay is not { } day)
        {
            return null;
        }

        var month = YearMonth.From(BalanceReferenceDate);
        var first = month.DayClamped(day) > BalanceReferenceDate ? month : month.AddMonths(1);
        return first.AddMonths(k - 1).DayClamped(day);
    }

    private void RefreshStatus(DateOnly on, DateTimeOffset now)
    {
        if (CurrentBalance.Amount <= PaidOffThreshold && Status == DebtStatus.Active)
        {
            CurrentBalance = Money.Zero(CurrentBalance.Currency);
            Status = DebtStatus.PaidOff;
            PaidOffOn = on;
            Raise(new DebtPaidOff(WorkspaceId, Id, on, now));
        }
        else if (CurrentBalance.Amount > PaidOffThreshold && Status == DebtStatus.PaidOff)
        {
            Status = DebtStatus.Active;
            PaidOffOn = null;
        }
    }

    private static bool IsAmount(decimal? value, bool allowZero) =>
        value is null || (allowZero ? value >= 0m : value > 0m) && value <= MaxAmount && decimal.Round(value.Value, 2) == value;
}

/// <summary>Pagamento registrado (FIN-054). <c>BalanceReduction</c> guarda quanto o saldo caiu, para desfazer com exatidão.</summary>
public sealed class DebtPayment : Entity, IWorkspaceOwned
{
    private DebtPayment()
    {
    }

    internal DebtPayment(Guid workspaceId, Guid debtId, DateOnly date, decimal amount, decimal? principal, decimal? interest, DebtPaymentKind kind, Guid? transactionId, decimal balanceReduction)
    {
        WorkspaceId = workspaceId;
        DebtId = debtId;
        Date = date;
        Amount = amount;
        Principal = principal;
        Interest = interest;
        Kind = kind;
        TransactionId = transactionId;
        BalanceReduction = balanceReduction;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid DebtId { get; private set; }

    public DateOnly Date { get; private set; }

    public decimal Amount { get; private set; }

    public decimal? Principal { get; private set; }

    public decimal? Interest { get; private set; }

    public DebtPaymentKind Kind { get; private set; }

    public Guid? TransactionId { get; private set; }

    public decimal BalanceReduction { get; private set; }
}

/// <summary>Histórico imutável do saldo (BR-DEBT-007).</summary>
public sealed class DebtBalanceRecord : Entity, IWorkspaceOwned
{
    private DebtBalanceRecord()
    {
    }

    internal DebtBalanceRecord(Guid workspaceId, Guid debtId, DateOnly referenceDate, decimal balance, DebtBalanceSource source, DateTimeOffset recordedAt)
    {
        WorkspaceId = workspaceId;
        DebtId = debtId;
        ReferenceDate = referenceDate;
        Balance = balance;
        Source = source;
        RecordedAt = recordedAt;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid DebtId { get; private set; }

    public DateOnly ReferenceDate { get; private set; }

    public decimal Balance { get; private set; }

    public DebtBalanceSource Source { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }
}

[DomainEventName("debts.debt-paid-off.v1")]
public sealed record DebtPaidOff(Guid WorkspaceId, Guid DebtId, DateOnly PaidOffOn, DateTimeOffset OccurredAt) : IWorkspaceEvent;

public static class DebtErrors
{
    public static readonly Error InvalidCreditor = Error.Validation("Debt.InvalidCreditor", $"Informe o credor com até {Debt.CreditorMaxLength} caracteres.");
    public static readonly Error InvalidType = Error.Validation("Debt.InvalidType", "Tipo de dívida ou sistema de amortização inválido.");
    public static readonly Error InvalidBalance = Error.Validation("Debt.InvalidBalance", "Informe o saldo devedor maior que zero, com até 2 casas decimais.");
    public static readonly Error InvalidRate = Error.Validation("Debt.InvalidRate", "Informe a taxa entre 0% e 1.000%.");
    public static readonly Error InvalidInstallments = Error.Validation("Debt.InvalidInstallments", "Parcelas de 1 a 600, e as restantes não podem passar do total.");
    public static readonly Error InvalidAmount = Error.Validation("Debt.InvalidAmount", "Informe valores maiores que zero, com até 2 casas decimais.");
    public static readonly Error InvalidDueDay = Error.Validation("Debt.InvalidDueDay", "Dia de vencimento de 1 a 31.");
    public static readonly Error InvalidNotes = Error.Validation("Debt.InvalidNotes", $"Observações com até {Debt.NotesMaxLength} caracteres.");
    public static readonly Error PaymentSplitMismatch = Error.Validation("Debt.PaymentSplitMismatch", "Amortização mais juros precisam somar o valor pago.");
    public static readonly Error AlreadyPaidOff = Error.Conflict("Debt.AlreadyPaidOff", "Esta dívida já está quitada.");
    public static readonly Error NotFound = Error.NotFound("Debt.NotFound", "Dívida não encontrada.");
    public static readonly Error PaymentNotFound = Error.NotFound("Debt.PaymentNotFound", "Pagamento não encontrado.");
    public static readonly Error NoDebtsToPlan = Error.Validation("Debt.NoDebtsToPlan", "Cadastre ao menos uma dívida ativa com saldo para simular.");
    public static readonly Error FutureDate = Error.Validation("Debt.FutureDate", "A data não pode ser no futuro.");
    public static readonly Error RecurringNotFound = Error.Validation("Debt.RecurringNotFound", "Recorrência de despesa não encontrada.");
    public static readonly Error InvalidBudget = Error.Validation("Debt.InvalidBudget", "Informe um valor mensal para dívidas maior que zero.");
}

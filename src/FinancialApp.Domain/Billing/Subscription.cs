using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Billing;

/// <summary>
/// Assinatura do workspace (pagador = Owner, D2). Máquina de estados de docs/13-subscription-billing.md §4: o estado
/// real é decidido no backend (webhooks e jobs), nunca pelo front-end. Toda transição gera histórico.
/// </summary>
public sealed class Subscription : AggregateRoot, IWorkspaceOwned, IAuditable
{
    public const string PlanCode = "standard-monthly-brl";
    public static readonly Money MonthlyPrice = Money.Of(19.90m);
    public static readonly TimeSpan TrialLength = TimeSpan.FromDays(30);

    private readonly List<SubscriptionStatusChange> _history = [];

    private Subscription()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid PayerUserId { get; private set; }

    public PaymentProvider Provider { get; private set; }

    public string ExternalCustomerId { get; private set; } = string.Empty;

    public string ExternalSubscriptionId { get; private set; } = string.Empty;

    public string Plan { get; private set; } = PlanCode;

    public Money Price { get; private set; } = MonthlyPrice;

    public StoredPaymentMethod PaymentMethod { get; private set; } = default!;

    public SubscriptionStatus Status { get; private set; }

    public DateTimeOffset TrialStartedAt { get; private set; }

    public DateTimeOffset TrialEndsAt { get; private set; }

    public DateTimeOffset? SubscriptionStartedAt { get; private set; }

    public DateTimeOffset? CurrentPeriodEnd { get; private set; }

    public DateTimeOffset? NextBillingAt { get; private set; }

    public DateTimeOffset? PastDueSince { get; private set; }

    public DateTimeOffset? SuspendedAt { get; private set; }

    public DateTimeOffset? CanceledAt { get; private set; }

    public DateTimeOffset? ExpiredAt { get; private set; }

    public int FailedPaymentCount { get; private set; }

    /// <summary>Momento do último evento aplicado: eventos mais antigos não regridem o estado (§4.1).</summary>
    public DateTimeOffset LastTransitionAt { get; private set; }

    /// <summary>Lembretes de fim de trial já enviados (dias antes: 7, 3, 1) — idempotência do job.</summary>
    public int TrialRemindersSent { get; private set; }

    public IReadOnlyCollection<SubscriptionStatusChange> History => _history.AsReadOnly();

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsTerminal => Status is SubscriptionStatus.Expired;

    /// <summary>Até quando o acesso completo vale num cancelamento (fim do período pago ou do trial).</summary>
    public DateTimeOffset AccessEndsAt => CurrentPeriodEnd ?? TrialEndsAt;

    public static Subscription StartTrial(
        Guid workspaceId,
        Guid payerUserId,
        PaymentProvider provider,
        string externalCustomerId,
        string externalSubscriptionId,
        StoredPaymentMethod paymentMethod,
        DateTimeOffset now)
    {
        Guard.NotEmpty(workspaceId);
        Guard.NotEmpty(payerUserId);
        var subscription = new Subscription
        {
            WorkspaceId = workspaceId,
            PayerUserId = payerUserId,
            Provider = provider,
            ExternalCustomerId = Guard.NotNullOrWhiteSpace(externalCustomerId),
            ExternalSubscriptionId = Guard.NotNullOrWhiteSpace(externalSubscriptionId),
            PaymentMethod = paymentMethod,
            Status = SubscriptionStatus.Trialing,
            TrialStartedAt = now,
            TrialEndsAt = now + TrialLength,
            NextBillingAt = now + TrialLength,
            LastTransitionAt = now,
        };
        subscription.Record(null, SubscriptionStatus.Trialing, "TrialStarted", now);
        subscription.Raise(new TrialStarted(workspaceId, subscription.Id, subscription.TrialEndsAt, now));
        return subscription;
    }

    public SubscriptionAccess AccessAt(DateTimeOffset now) => Status switch
    {
        SubscriptionStatus.Trialing or SubscriptionStatus.Active or SubscriptionStatus.PastDue => SubscriptionAccess.Full,
        SubscriptionStatus.Canceled when now < AccessEndsAt => SubscriptionAccess.Full,
        SubscriptionStatus.Suspended => SubscriptionAccess.ReadOnly,
        _ => SubscriptionAccess.Blocked,
    };

    /// <summary>Cobrança aprovada: Trialing/PastDue/Suspended → Active (período mensal a partir do pagamento).</summary>
    public Result PaymentApproved(DateTimeOffset occurredAt, DateTimeOffset periodEnd, string trigger = "PaymentApproved")
    {
        var check = Ensure(occurredAt, SubscriptionStatus.Trialing, SubscriptionStatus.Active, SubscriptionStatus.PastDue, SubscriptionStatus.Suspended);
        if (check.IsFailure)
        {
            return check;
        }

        var wasActive = Status == SubscriptionStatus.Active;
        SubscriptionStartedAt ??= occurredAt;
        CurrentPeriodEnd = periodEnd;
        NextBillingAt = periodEnd;
        PastDueSince = null;
        SuspendedAt = null;
        FailedPaymentCount = 0;
        Transition(SubscriptionStatus.Active, trigger, occurredAt);
        if (!wasActive)
        {
            Raise(new SubscriptionActivated(WorkspaceId, Id, occurredAt));
        }

        Raise(new PaymentReceived(WorkspaceId, Id, Price.Amount, periodEnd, occurredAt));

        return Result.Success();
    }

    /// <summary>Cobrança recusada: Trialing/Active/PastDue → PastDue (tolerância, acesso mantido).</summary>
    public Result PaymentRejected(DateTimeOffset occurredAt)
    {
        var check = Ensure(occurredAt, SubscriptionStatus.Trialing, SubscriptionStatus.Active, SubscriptionStatus.PastDue);
        if (check.IsFailure)
        {
            return check;
        }

        FailedPaymentCount++;
        PastDueSince ??= occurredAt;
        Transition(SubscriptionStatus.PastDue, "PaymentRejected", occurredAt);
        Raise(new PaymentFailed(WorkspaceId, Id, FailedPaymentCount, occurredAt));
        return Result.Success();
    }

    /// <summary>Tolerância esgotada (job) ou pausa do gateway: → Suspended (somente leitura).</summary>
    public Result Suspend(DateTimeOffset occurredAt, string trigger)
    {
        var check = Ensure(occurredAt, SubscriptionStatus.PastDue, SubscriptionStatus.Active);
        if (check.IsFailure)
        {
            return check;
        }

        SuspendedAt = occurredAt;
        Transition(SubscriptionStatus.Suspended, trigger, occurredAt);
        Raise(new SubscriptionSuspended(WorkspaceId, Id, occurredAt));
        return Result.Success();
    }

    /// <summary>Cancelamento pelo usuário ou gateway; acesso segue até <see cref="AccessEndsAt"/>.</summary>
    public Result Cancel(DateTimeOffset occurredAt, string trigger)
    {
        var check = Ensure(occurredAt, SubscriptionStatus.Trialing, SubscriptionStatus.Active, SubscriptionStatus.PastDue, SubscriptionStatus.Suspended);
        if (check.IsFailure)
        {
            return check;
        }

        CanceledAt = occurredAt;
        NextBillingAt = null;
        Transition(SubscriptionStatus.Canceled, trigger, occurredAt);
        Raise(new SubscriptionCanceled(WorkspaceId, Id, AccessEndsAt, occurredAt));
        return Result.Success();
    }

    /// <summary>Job: cancelada após o fim do acesso, ou suspensa além do limite → Expired.</summary>
    public Result Expire(DateTimeOffset now, string trigger)
    {
        var check = Ensure(now, SubscriptionStatus.Canceled, SubscriptionStatus.Suspended);
        if (check.IsFailure)
        {
            return check;
        }

        ExpiredAt = now;
        NextBillingAt = null;
        Transition(SubscriptionStatus.Expired, trigger, now);
        return Result.Success();
    }

    public void UpdatePaymentMethod(StoredPaymentMethod paymentMethod) => PaymentMethod = paymentMethod;

    /// <summary>FIN-013: com a transferência de propriedade, a assinatura passa a ser paga pelo novo dono.</summary>
    public void ChangePayer(Guid payerUserId, StoredPaymentMethod paymentMethod)
    {
        PayerUserId = Guard.NotEmpty(payerUserId);
        PaymentMethod = paymentMethod;
    }

    /// <summary>
    /// Rotina diária (docs/13 §6): lembretes de fim de trial (7/3/1 dias), suspensão após a tolerância, expiração
    /// de suspensas e de canceladas sem acesso. Idempotente: rodar duas vezes no mesmo dia não repete efeitos.
    /// </summary>
    /// <returns>Verdadeiro se algo mudou.</returns>
    public bool RunDailyCheck(DateTimeOffset now, DunningPolicy policy) => Status switch
    {
        SubscriptionStatus.Trialing => SendTrialReminderIfDue(now),
        SubscriptionStatus.PastDue when PastDueSince + TimeSpan.FromDays(policy.GracePeriodDays) <= now =>
            Suspend(now, "GracePeriodExpired").IsSuccess,
        SubscriptionStatus.Suspended when SuspendedAt + TimeSpan.FromDays(policy.SuspendedToExpiredDays) <= now =>
            Expire(now, "SuspendedLimitReached").IsSuccess,
        SubscriptionStatus.Canceled when AccessEndsAt <= now => Expire(now, "AccessPeriodEnded").IsSuccess,
        _ => false,
    };

    private bool SendTrialReminderIfDue(DateTimeOffset now)
    {
        var daysLeft = (int)Math.Ceiling((TrialEndsAt - now).TotalDays);
        var threshold = daysLeft switch
        {
            <= 0 => 0,
            1 => 1,
            <= 3 => 3,
            <= 7 => 7,
            _ => 0,
        };

        if (threshold == 0 || !MarkTrialReminder(threshold))
        {
            return false;
        }

        Raise(new TrialEndingSoon(WorkspaceId, Id, threshold, TrialEndsAt, Price.Amount, now));
        return true;
    }

    /// <summary>Marca lembrete de fim de trial enviado (bit por dia: 7, 3, 1). Retorna falso se já enviado.</summary>
    public bool MarkTrialReminder(int daysBefore)
    {
        var bit = daysBefore switch { 7 => 1, 3 => 2, 1 => 4, _ => throw new ArgumentOutOfRangeException(nameof(daysBefore)) };
        if ((TrialRemindersSent & bit) != 0)
        {
            return false;
        }

        TrialRemindersSent |= bit;
        return true;
    }

    private Result Ensure(DateTimeOffset occurredAt, params SubscriptionStatus[] allowedFrom)
    {
        if (occurredAt < LastTransitionAt)
        {
            return BillingErrors.OutOfOrder;
        }

        return allowedFrom.Contains(Status) ? Result.Success() : BillingErrors.InvalidTransition;
    }

    private void Transition(SubscriptionStatus to, string trigger, DateTimeOffset at)
    {
        var from = Status;
        Status = to;
        LastTransitionAt = at;
        Record(from, to, trigger, at);
    }

    private void Record(SubscriptionStatus? from, SubscriptionStatus to, string trigger, DateTimeOffset at) =>
        _history.Add(new SubscriptionStatusChange(WorkspaceId, Id, from, to, trigger, at));
}

/// <summary>Histórico imutável de transições (auditoria e suporte).</summary>
public sealed class SubscriptionStatusChange : Entity, IWorkspaceOwned
{
    private SubscriptionStatusChange()
    {
    }

    internal SubscriptionStatusChange(Guid workspaceId, Guid subscriptionId, SubscriptionStatus? from, SubscriptionStatus to, string trigger, DateTimeOffset occurredAt)
    {
        WorkspaceId = workspaceId;
        SubscriptionId = subscriptionId;
        FromStatus = from;
        ToStatus = to;
        Trigger = trigger;
        OccurredAt = occurredAt;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid SubscriptionId { get; private set; }

    public SubscriptionStatus? FromStatus { get; private set; }

    public SubscriptionStatus ToStatus { get; private set; }

    public string Trigger { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }
}

/// <summary>Cobrança registrada a partir do gateway (aprovada ou recusada).</summary>
public sealed class Payment : Entity, IWorkspaceOwned
{
    private Payment()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid SubscriptionId { get; private set; }

    public PaymentProvider Provider { get; private set; }

    public string ExternalPaymentId { get; private set; } = string.Empty;

    public Money Amount { get; private set; } = Money.Zero();

    public PaymentStatus Status { get; private set; }

    public string? FailureCode { get; private set; }

    public DateTimeOffset AttemptedAt { get; private set; }

    public static Payment Record(Subscription subscription, string externalPaymentId, Money amount, PaymentStatus status, string? failureCode, DateTimeOffset attemptedAt) => new()
    {
        WorkspaceId = subscription.WorkspaceId,
        SubscriptionId = subscription.Id,
        Provider = subscription.Provider,
        ExternalPaymentId = Guard.NotNullOrWhiteSpace(externalPaymentId),
        Amount = amount,
        Status = status,
        FailureCode = failureCode,
        AttemptedAt = attemptedAt,
    };
}

[DomainEventName("billing.trial-started.v1")]
public sealed record TrialStarted(Guid WorkspaceId, Guid SubscriptionId, DateTimeOffset TrialEndsAt, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("billing.subscription-activated.v1")]
public sealed record SubscriptionActivated(Guid WorkspaceId, Guid SubscriptionId, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("billing.payment-received.v1")]
public sealed record PaymentReceived(Guid WorkspaceId, Guid SubscriptionId, decimal Amount, DateTimeOffset PaidUntil, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("billing.trial-ending-soon.v1")]
public sealed record TrialEndingSoon(Guid WorkspaceId, Guid SubscriptionId, int DaysBefore, DateTimeOffset TrialEndsAt, decimal Amount, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("billing.payment-failed.v1")]
public sealed record PaymentFailed(Guid WorkspaceId, Guid SubscriptionId, int FailedCount, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("billing.subscription-suspended.v1")]
public sealed record SubscriptionSuspended(Guid WorkspaceId, Guid SubscriptionId, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("billing.subscription-canceled.v1")]
public sealed record SubscriptionCanceled(Guid WorkspaceId, Guid SubscriptionId, DateTimeOffset AccessEndsAt, DateTimeOffset OccurredAt) : IWorkspaceEvent;

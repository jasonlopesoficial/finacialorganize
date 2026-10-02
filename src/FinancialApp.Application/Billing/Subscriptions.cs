using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Billing;

/// <summary>Nível de acesso do workspace atual conforme a assinatura (sem assinatura = bloqueado).</summary>
public interface ISubscriptionAccessReader
{
    Task<SubscriptionAccess> GetAccessAsync(CancellationToken cancellationToken);
}

/// <summary>Consultas de cobrança que atravessam workspaces (allowlist do filtro de tenant).</summary>
public interface IBillingDirectory
{
    /// <summary>Um trial por pessoa (docs/13 §10): a pessoa já iniciou trial como pagadora em algum workspace?</summary>
    Task<bool> HasUsedTrialAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Localiza a assinatura pelo id externo do gateway (processamento de webhook).</summary>
    Task<(Guid WorkspaceId, Guid SubscriptionId)?> FindByExternalIdAsync(PaymentProvider provider, string externalSubscriptionId, CancellationToken cancellationToken);

    /// <summary>Assinaturas que a rotina diária pode precisar alterar (trial a até 7 dias do fim, pendentes, suspensas, canceladas).</summary>
    Task<IReadOnlyList<(Guid WorkspaceId, Guid SubscriptionId)>> ListForDailyCheckAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

internal sealed class SubscriptionAccessReader(IAppDbContext db, ITenantContext tenant, TimeProvider clock) : ISubscriptionAccessReader
{
    public async Task<SubscriptionAccess> GetAccessAsync(CancellationToken cancellationToken)
    {
        if (!tenant.HasWorkspace)
        {
            return SubscriptionAccess.Blocked;
        }

        var current = await db.Set<Subscription>().AsNoTracking()
            .OrderByDescending(s => s.TrialStartedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return current?.AccessAt(clock.GetUtcNow()) ?? SubscriptionAccess.Blocked;
    }
}

// ---------- Visão da assinatura ----------

public sealed record SubscriptionView(
    SubscriptionStatus? Status,
    SubscriptionAccess Access,
    bool CanManage,
    DateTimeOffset? TrialEndsAt,
    DateTimeOffset? AccessEndsAt,
    DateTimeOffset? NextBillingAt,
    decimal Price,
    string? CardBrand,
    string? CardLast4,
    IReadOnlyList<PaymentView> Payments);

public sealed record PaymentView(DateTimeOffset AttemptedAt, decimal Amount, PaymentStatus Status);

/// <summary>Estado da assinatura para banner e página. Detalhes de cobrança só para quem gerencia (Owner).</summary>
[RequiresPermission(Permission.SubscriptionView)]
public sealed record GetSubscriptionQuery : IQuery<Result<SubscriptionView>>;

public sealed class GetSubscriptionHandler(IAppDbContext db, CurrentMembership membership, TimeProvider clock)
    : IQueryHandler<GetSubscriptionQuery, Result<SubscriptionView>>
{
    public async Task<Result<SubscriptionView>> Handle(GetSubscriptionQuery query, CancellationToken cancellationToken)
    {
        var canManage = membership.Role is { } role && RolePermissions.Allows(role, Permission.BillingManage);
        var subscription = await db.Set<Subscription>().AsNoTracking().OrderByDescending(s => s.TrialStartedAt).FirstOrDefaultAsync(cancellationToken);
        if (subscription is null)
        {
            return new SubscriptionView(null, SubscriptionAccess.Blocked, canManage, null, null, null, Subscription.MonthlyPrice.Amount, null, null, []);
        }

        var payments = canManage
            ? await db.Set<Payment>().AsNoTracking()
                .Where(p => p.SubscriptionId == subscription.Id)
                .OrderByDescending(p => p.AttemptedAt)
                .Take(24)
                .Select(p => new PaymentView(p.AttemptedAt, p.Amount.Amount, p.Status))
                .ToListAsync(cancellationToken)
            : [];

        return new SubscriptionView(
            subscription.Status,
            subscription.AccessAt(clock.GetUtcNow()),
            canManage,
            subscription.TrialEndsAt,
            subscription.AccessEndsAt,
            canManage ? subscription.NextBillingAt : null,
            subscription.Price.Amount,
            canManage ? subscription.PaymentMethod.Brand : null,
            canManage ? subscription.PaymentMethod.Last4 : null,
            payments);
    }
}

// ---------- Iniciar trial ----------

/// <summary>FIN-014/015: trial de 30 dias com cartão tokenizado no gateway. Só o Owner (BillingManage).</summary>
[RequiresPermission(Permission.BillingManage)]
public sealed record StartTrialCommand(string PaymentMethodToken, bool AcceptedSubscriptionTerms) : ICommand<Result>;

public sealed class StartTrialValidator : AbstractValidator<StartTrialCommand>
{
    public StartTrialValidator()
    {
        RuleFor(x => x.PaymentMethodToken).NotEmpty().WithMessage("Escolha um cartão.").MaximumLength(200);
        RuleFor(x => x.AcceptedSubscriptionTerms).Equal(true).WithMessage("Para iniciar, aceite as condições da assinatura.");
    }
}

public sealed class StartTrialHandler(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IUserAccountReader accounts,
    IBillingDirectory billing,
    IPaymentGateway gateway,
    IAuditService audit,
    TimeProvider clock) : ICommandHandler<StartTrialCommand, Result>
{
    public async Task<Result> Handle(StartTrialCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId!.Value;
        var workspaceId = tenant.WorkspaceId;

        if (await db.Set<Subscription>().AnyAsync(s => s.Status != SubscriptionStatus.Canceled && s.Status != SubscriptionStatus.Expired, cancellationToken))
        {
            return BillingErrors.AlreadySubscribed;
        }

        if (await billing.HasUsedTrialAsync(userId, cancellationToken))
        {
            return BillingErrors.TrialAlreadyUsed;
        }

        var account = await accounts.GetAsync(userId, cancellationToken);
        var customer = await gateway.CreateCustomerAsync(userId, account!.Email, cancellationToken);
        if (customer.IsFailure)
        {
            return customer.Error;
        }

        // Só o token chega aqui; o gateway devolve dados exibíveis do cartão.
        var card = await gateway.AttachPaymentMethodAsync(customer.Value.ExternalCustomerId, command.PaymentMethodToken, cancellationToken);
        if (card.IsFailure)
        {
            return card.Error;
        }

        var external = await gateway.CreateSubscriptionAsync(
            customer.Value.ExternalCustomerId,
            card.Value.ExternalId,
            Subscription.MonthlyPrice,
            (int)Subscription.TrialLength.TotalDays,
            idempotencyKey: workspaceId.ToString("N"),
            cancellationToken);
        if (external.IsFailure)
        {
            return external.Error;
        }

        var subscription = Subscription.StartTrial(
            workspaceId,
            userId,
            gateway.Provider,
            customer.Value.ExternalCustomerId,
            external.Value.ExternalSubscriptionId,
            StoredPaymentMethod.Create(card.Value.ExternalId, card.Value.Brand, card.Value.Last4, card.Value.ExpMonth, card.Value.ExpYear),
            clock.GetUtcNow());

        db.Set<Subscription>().Add(subscription);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("billing.trial.started", nameof(Subscription), subscription.Id), cancellationToken);
        return Result.Success();
    }
}

// ---------- Cancelar / trocar cartão ----------

/// <summary>FIN-018: cancela no gateway; acesso segue até o fim do período pago (ou do trial).</summary>
[RequiresPermission(Permission.BillingManage)]
public sealed record CancelSubscriptionCommand : ICommand<Result>;

/// <summary>FIN-017: troca o cartão por um novo token do gateway.</summary>
[RequiresPermission(Permission.BillingManage)]
public sealed record UpdatePaymentMethodCommand(string PaymentMethodToken) : ICommand<Result>;

public sealed class SubscriptionManagementHandlers(IAppDbContext db, IPaymentGateway gateway, IAuditService audit, TimeProvider clock)
    : ICommandHandler<CancelSubscriptionCommand, Result>, ICommandHandler<UpdatePaymentMethodCommand, Result>
{
    private static readonly Error NoSubscription = Error.NotFound("Subscription.NotFound", "Não há assinatura vigente.");

    public async Task<Result> Handle(CancelSubscriptionCommand command, CancellationToken cancellationToken)
    {
        var subscription = await CurrentAsync(cancellationToken);
        if (subscription is null)
        {
            return NoSubscription;
        }

        var canceled = subscription.Cancel(clock.GetUtcNow(), "UserRequested");
        if (canceled.IsFailure)
        {
            return canceled;
        }

        var external = await gateway.CancelSubscriptionAsync(subscription.ExternalSubscriptionId, cancellationToken);
        if (external.IsFailure)
        {
            return external;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("billing.subscription.canceled", nameof(Subscription), subscription.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(UpdatePaymentMethodCommand command, CancellationToken cancellationToken)
    {
        var subscription = await CurrentAsync(cancellationToken);
        if (subscription is null)
        {
            return NoSubscription;
        }

        var card = await gateway.UpdatePaymentMethodAsync(subscription.ExternalSubscriptionId, subscription.ExternalCustomerId, command.PaymentMethodToken, cancellationToken);
        if (card.IsFailure)
        {
            return card.Error;
        }

        subscription.UpdatePaymentMethod(StoredPaymentMethod.Create(card.Value.ExternalId, card.Value.Brand, card.Value.Last4, card.Value.ExpMonth, card.Value.ExpYear));
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("billing.payment-method.updated", nameof(Subscription), subscription.Id), cancellationToken);
        return Result.Success();
    }

    private Task<Subscription?> CurrentAsync(CancellationToken cancellationToken) =>
        db.Set<Subscription>()
            .Where(s => s.Status != SubscriptionStatus.Expired)
            .OrderByDescending(s => s.TrialStartedAt)
            .FirstOrDefaultAsync(cancellationToken);
}

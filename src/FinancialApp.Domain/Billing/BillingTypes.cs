using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Billing;

public enum SubscriptionStatus
{
    Trialing = 1,
    Active = 2,
    PastDue = 3,
    Suspended = 4,
    Canceled = 5,
    Expired = 6,
}

/// <summary>Nível de acesso ao produto derivado do estado (docs/13-subscription-billing.md §5).</summary>
public enum SubscriptionAccess
{
    /// <summary>Uso completo (Trialing, Active, PastDue em tolerância, Canceled antes do fim do período).</summary>
    Full = 1,

    /// <summary>Somente leitura + exportação + regularização (Suspended).</summary>
    ReadOnly = 2,

    /// <summary>Só assinatura, exportação e exclusão de conta (Expired ou sem assinatura).</summary>
    Blocked = 3,
}

public enum PaymentProvider
{
    Fake = 1,
    MercadoPago = 2,
    Stripe = 3,
}

public enum PaymentStatus
{
    Approved = 1,
    Rejected = 2,
}

/// <summary>Cartão salvo: só dados exibíveis devolvidos pelo gateway. Nunca PAN ou CVV (CLAUDE.md §6).</summary>
public sealed record StoredPaymentMethod(string ExternalId, string Brand, string Last4, int ExpMonth, int ExpYear)
{
    public static StoredPaymentMethod Create(string externalId, string brand, string last4, int expMonth, int expYear)
    {
        Guard.NotNullOrWhiteSpace(externalId);
        if (last4.Length != 4 || !last4.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("Últimos 4 dígitos inválidos.", nameof(last4));
        }

        Guard.InRange(expMonth, 1, 12);
        return new StoredPaymentMethod(externalId, brand, last4, expMonth, expYear);
    }
}

public static class BillingErrors
{
    public static readonly Error InvalidTransition = Error.Conflict("Subscription.InvalidTransition", "Esta operação não é possível no estado atual da assinatura.");
    public static readonly Error OutOfOrder = Error.Conflict("Subscription.OutOfOrderEvent", "Evento mais antigo que a última alteração da assinatura.");
    public static readonly Error AlreadySubscribed = Error.Conflict("Subscription.AlreadyExists", "Este espaço já tem uma assinatura vigente.");
    public static readonly Error TrialAlreadyUsed = Error.Conflict("Subscription.TrialAlreadyUsed", "Você já usou o período gratuito. A assinatura paga estará disponível em breve.");
}

/// <summary>Prazos do dunning (docs/13 §6, proposta NEEDS DECISION de produto). Em configuração (<c>Billing</c>).</summary>
public sealed record DunningPolicy(int GracePeriodDays = 7, int SuspendedToExpiredDays = 30);

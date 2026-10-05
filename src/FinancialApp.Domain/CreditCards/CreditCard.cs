using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Installments;

namespace FinancialApp.Domain.CreditCards;

public enum CardBrand
{
    Visa = 1,
    Mastercard = 2,
    Elo = 3,
    Amex = 4,
    Hipercard = 5,
    Other = 6,
}

public enum CreditCardStatus
{
    Active = 1,
    Archived = 2,
}

/// <summary>
/// Cartão de crédito do usuário final (BR-CARD-001..007). Só apelido, bandeira e, opcionalmente, os 4 últimos
/// dígitos para identificação visual: nunca número completo, CVV ou validade (BR-CARD-002).
/// </summary>
public sealed class CreditCard : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int NameMaxLength = 60;
    public const decimal MaxLimit = 999_999_999m;

    private CreditCard()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public CardBrand Brand { get; private set; }

    public Money CreditLimit { get; private set; } = Money.Zero();

    public int ClosingDay { get; private set; }

    public int DueDay { get; private set; }

    public bool ClosingDayPurchaseGoesToNextInvoice { get; private set; } = true;

    public Guid? PaymentAccountId { get; private set; }

    public string? Last4 { get; private set; }

    public string Color { get; private set; } = "#475569";

    public CreditCardStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public CardCycle Cycle => new(ClosingDay, DueDay, ClosingDayPurchaseGoesToNextInvoice);

    public static Result<CreditCard> Create(
        Guid workspaceId,
        string name,
        CardBrand brand,
        decimal creditLimit,
        int closingDay,
        int dueDay,
        Guid? paymentAccountId,
        string? last4,
        string? color,
        bool closingDayPurchaseGoesToNextInvoice = true)
    {
        var card = new CreditCard { WorkspaceId = Guard.NotEmpty(workspaceId), Status = CreditCardStatus.Active };
        var applied = card.Update(name, brand, creditLimit, closingDay, dueDay, paymentAccountId, last4, color, closingDayPurchaseGoesToNextInvoice);
        return applied.IsFailure ? applied.Error : card;
    }

    /// <summary>
    /// BR-CARD-005: mudar fechamento/vencimento vale para faturas ainda não criadas; as existentes guardam as
    /// próprias datas. (Realocar lançamentos futuros com prévia fica para a V1.)
    /// </summary>
    public Result Update(
        string name,
        CardBrand brand,
        decimal creditLimit,
        int closingDay,
        int dueDay,
        Guid? paymentAccountId,
        string? last4,
        string? color,
        bool closingDayPurchaseGoesToNextInvoice = true)
    {
        var text = TextNormalizer.CollapseSpaces(name);
        if (text.Length is < 1 or > NameMaxLength)
        {
            return CreditCardErrors.InvalidName;
        }

        if (!Enum.IsDefined(brand))
        {
            return CreditCardErrors.InvalidBrand;
        }

        if (creditLimit < 0m || creditLimit > MaxLimit || decimal.Round(creditLimit, 2) != creditLimit)
        {
            return CreditCardErrors.InvalidLimit;
        }

        if (closingDay is < 1 or > 31 || dueDay is < 1 or > 31)
        {
            return CreditCardErrors.InvalidDays;
        }

        var digits = string.IsNullOrWhiteSpace(last4) ? null : last4.Trim();
        if (digits is not null && (digits.Length != 4 || !digits.All(char.IsAsciiDigit)))
        {
            return CreditCardErrors.InvalidLast4;
        }

        if (color is not null && !HexColor.IsValid(color))
        {
            return CreditCardErrors.InvalidColor;
        }

        Name = text;
        Brand = brand;
        CreditLimit = Money.Of(creditLimit);
        ClosingDay = closingDay;
        DueDay = dueDay;
        ClosingDayPurchaseGoesToNextInvoice = closingDayPurchaseGoesToNextInvoice;
        PaymentAccountId = paymentAccountId;
        Last4 = digits;
        Color = color?.ToUpperInvariant() ?? Color;
        return Result.Success();
    }

    public Result Archive()
    {
        if (Status == CreditCardStatus.Archived)
        {
            return CreditCardErrors.AlreadyArchived;
        }

        Status = CreditCardStatus.Archived;
        return Result.Success();
    }

    public Result Unarchive()
    {
        if (Status == CreditCardStatus.Active)
        {
            return CreditCardErrors.NotArchived;
        }

        Status = CreditCardStatus.Active;
        return Result.Success();
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }
}

/// <summary>
/// Fatura (BR-BILL-001..013), criada sob demanda ao receber o primeiro lançamento; única por (cartão, mês de
/// referência). Guarda só as datas do ciclo: total, pago, saldo transportado e situação (aberta, fechada, paga,
/// parcialmente paga, vencida) são <b>calculados</b> dos lançamentos, nunca armazenados (sem cache para divergir).
/// </summary>
public sealed class CreditCardInvoice : Entity, IWorkspaceOwned
{
    private CreditCardInvoice()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid CreditCardId { get; private set; }

    /// <summary>1º dia do mês do vencimento (BR-BILL-005).</summary>
    public DateOnly ReferenceMonth { get; private set; }

    public DateOnly PeriodStart { get; private set; }

    public DateOnly ClosingDate { get; private set; }

    public DateOnly DueDate { get; private set; }

    public static CreditCardInvoice Open(CreditCard card, InvoiceDates dates) => new()
    {
        WorkspaceId = card.WorkspaceId,
        CreditCardId = card.Id,
        ReferenceMonth = dates.ReferenceMonth,
        PeriodStart = dates.PeriodStart,
        ClosingDate = dates.ClosingDate,
        DueDate = dates.DueDate,
    };
}

public enum InvoiceStatus
{
    Open = 1,
    Closed = 2,
    PartiallyPaid = 3,
    Paid = 4,
}

/// <summary>Situação derivada (BR-BILL-007): antes do fechamento é aberta; depois, conforme os pagamentos.</summary>
public static class InvoiceState
{
    /// <summary>Antes do fechamento é sempre aberta (pode receber compras); pagamento antecipado não a encerra.</summary>
    public static InvoiceStatus Of(DateOnly closingDate, decimal total, decimal paid, DateOnly today)
    {
        if (today < closingDate)
        {
            return InvoiceStatus.Open;
        }

        if (paid >= total)
        {
            return InvoiceStatus.Paid;
        }

        return paid > 0m ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Closed;
    }

    /// <summary>Vencida: não paga e vencimento antes de hoje.</summary>
    public static bool IsOverdue(InvoiceStatus status, DateOnly dueDate, DateOnly today) => status != InvoiceStatus.Paid && status != InvoiceStatus.Open && dueDate < today;
}

public enum InstallmentPlanStatus
{
    Active = 1,
    Canceled = 2,
}

/// <summary>Compra parcelada (BR-INST-001..005): um plano e N lançamentos, um por parcela.</summary>
public sealed class InstallmentPlan : Entity, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    private InstallmentPlan()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public Money TotalAmount { get; private set; } = Money.Zero();

    public int InstallmentCount { get; private set; }

    public Money FirstInstallmentAmount { get; private set; } = Money.Zero();

    public Money InstallmentAmount { get; private set; } = Money.Zero();

    public DateOnly PurchaseDate { get; private set; }

    public Guid? CreditCardId { get; private set; }

    public Guid CategoryId { get; private set; }

    public InstallmentPlanStatus Status { get; private set; }

    public string EngineVersion { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public static InstallmentPlan ForCard(Guid workspaceId, Guid creditCardId, Guid categoryId, string description, decimal total, IReadOnlyList<InstallmentLine> lines, DateOnly purchaseDate, string engineVersion) => new()
    {
        WorkspaceId = Guard.NotEmpty(workspaceId),
        CreditCardId = Guard.NotEmpty(creditCardId),
        CategoryId = Guard.NotEmpty(categoryId),
        Description = description,
        TotalAmount = Money.Of(total),
        InstallmentCount = lines.Count,
        FirstInstallmentAmount = Money.Of(lines[0].Amount),
        InstallmentAmount = Money.Of(lines[^1].Amount),
        PurchaseDate = purchaseDate,
        Status = InstallmentPlanStatus.Active,
        EngineVersion = engineVersion,
    };

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
        Status = InstallmentPlanStatus.Canceled;
    }

    /// <summary>Estorno da compra (FIN-043): o plano deixa de ter parcelas futuras.</summary>
    public void Cancel() => Status = InstallmentPlanStatus.Canceled;
}

public static class CreditCardErrors
{
    public static readonly Error InvalidName = Error.Validation("CreditCard.InvalidName", $"Informe um nome de 1 a {CreditCard.NameMaxLength} caracteres.");
    public static readonly Error InvalidBrand = Error.Validation("CreditCard.InvalidBrand", "Bandeira inválida.");
    public static readonly Error InvalidLimit = Error.Validation("CreditCard.InvalidLimit", "Informe um limite de zero ou mais, com até 2 casas decimais.");
    public static readonly Error InvalidDays = Error.Validation("CreditCard.InvalidDays", "Dias de fechamento e vencimento vão de 1 a 31.");
    public static readonly Error InvalidLast4 = Error.Validation("CreditCard.InvalidLast4", "Informe só os 4 últimos dígitos, ou deixe em branco. Nunca o número completo.");
    public static readonly Error InvalidColor = Error.Validation("CreditCard.InvalidColor", "Cor inválida.");
    public static readonly Error DuplicateName = Error.Conflict("CreditCard.DuplicateName", "Já existe um cartão com esse nome neste espaço.");
    public static readonly Error NotFound = Error.NotFound("CreditCard.NotFound", "Cartão não encontrado.");
    public static readonly Error NotActive = Error.Validation("CreditCard.NotActive", "Cartão não encontrado ou arquivado.");
    public static readonly Error AlreadyArchived = Error.Conflict("CreditCard.AlreadyArchived", "O cartão já está arquivado.");
    public static readonly Error NotArchived = Error.Conflict("CreditCard.NotArchived", "O cartão não está arquivado.");
    public static readonly Error HasTransactions = Error.Conflict("CreditCard.HasTransactions", "O cartão tem lançamentos e não pode ser excluído. Arquive-o para preservar o histórico.");
    public static readonly Error InvoiceNotFound = Error.NotFound("CreditCard.InvoiceNotFound", "Fatura não encontrada.");
    public static readonly Error PlanNotFound = Error.NotFound("CreditCard.PlanNotFound", "Compra parcelada não encontrada.");
    public static readonly Error NothingToAnticipate = Error.Validation("CreditCard.NothingToAnticipate", "Não há parcelas futuras nessa quantidade para antecipar.");
    public static readonly Error InvalidDiscount = Error.Validation("CreditCard.InvalidDiscount", "O desconto precisa ser de zero até menos que o valor antecipado, com até 2 casas decimais.");
    public static readonly Error PlanCanceled = Error.Validation("CreditCard.PlanCanceled", "Essa compra já foi estornada.");
    public static readonly Error InvalidInstallments = Error.Validation("CreditCard.InvalidInstallments", "Parcelas de 1 a 24 no cartão, e o valor de cada uma precisa ser de pelo menos R$ 0,01.");
}

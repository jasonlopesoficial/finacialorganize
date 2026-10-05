using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Onboarding;

/// <summary>Itens do checklist de primeiro acesso (FIN-095, docs/03 J3), na ordem de exibição.</summary>
public enum ChecklistItem
{
    AccountCreated = 1,
    FinancialProfile = 2,
    AddAccount = 3,
    AddCreditCard = 4,
    RegisterIncome = 5,
    RegisterExpenses = 6,
    InformDebts = 7,
    ReceiveDiagnosis = 8,
}

/// <summary>
/// Escolhas do workspace no checklist: itens marcados como "não se aplica" (ex.: "Não uso cartão", "Não tenho
/// dívidas") e se o checklist foi dispensado. O progresso em si é derivado dos dados reais, nunca gravado.
/// </summary>
public sealed class OnboardingChecklist : Entity, IWorkspaceOwned, IAuditable
{
    /// <summary>Itens que a pessoa pode declarar que não se aplicam a ela.</summary>
    public static readonly IReadOnlySet<ChecklistItem> Skippable = new HashSet<ChecklistItem> { ChecklistItem.AddCreditCard, ChecklistItem.InformDebts };

    private OnboardingChecklist()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public bool NoCreditCard { get; private set; }

    public bool NoDebts { get; private set; }

    public DateTimeOffset? DismissedAt { get; private set; }

    /// <summary>A pessoa escolheu não destacar o plano de recuperação no painel (FIN-114).</summary>
    public bool RecoveryModeHidden { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public static OnboardingChecklist For(Guid workspaceId) => new() { WorkspaceId = Guard.NotEmpty(workspaceId) };

    public bool IsSkipped(ChecklistItem item) => item switch
    {
        ChecklistItem.AddCreditCard => NoCreditCard,
        ChecklistItem.InformDebts => NoDebts,
        _ => false,
    };

    public Result Skip(ChecklistItem item, bool skipped)
    {
        switch (item)
        {
            case ChecklistItem.AddCreditCard:
                NoCreditCard = skipped;
                return Result.Success();
            case ChecklistItem.InformDebts:
                NoDebts = skipped;
                return Result.Success();
            default:
                return Error.Validation("Checklist.NotSkippable", "Este item não pode ser marcado como \"não se aplica\".");
        }
    }

    public void Dismiss(DateTimeOffset now) => DismissedAt ??= now;

    public void SetRecoveryModeHidden(bool hidden) => RecoveryModeHidden = hidden;
}

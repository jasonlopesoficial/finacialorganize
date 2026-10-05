using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Onboarding;

/// <summary>Etapas do perfil financeiro (FIN-094), na ordem do assistente.</summary>
public enum OnboardingStep
{
    Accounts = 1,
    Income = 2,
    Expenses = 3,
    Cards = 4,
    Debts = 5,
    Reserve = 6,
}

public enum IncomeType
{
    Fixed,
    Variable,
    Mixed,
}

/// <summary>
/// Respostas do perfil financeiro (docs/09 <c>onboarding_profiles</c>, BR-RES-002). Etapas puláveis e retomáveis:
/// guarda a etapa atual e as concluídas. Valores declarados são o fallback do diagnóstico quando ainda não há
/// movimentações registradas; contas, renda, cartões e dívidas viram registros reais pelos próprios casos de uso.
/// </summary>
public sealed class OnboardingProfile : AggregateRoot, IWorkspaceOwned, IAuditable
{
    public const int CurrentVersion = 1;
    public const decimal MaxAmount = 999_999_999m;

    public static readonly IReadOnlyList<string> GoalCodes = ["debts", "reserve", "organize", "home", "retirement", "travel", "education"];

    private List<string> _completedSteps = [];
    private List<string> _goals = [];

    private OnboardingProfile()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public OnboardingStep CurrentStep { get; private set; } = OnboardingStep.Accounts;

    public IReadOnlyList<string> CompletedSteps => _completedSteps.AsReadOnly();

    public decimal? DeclaredMonthlyIncome { get; private set; }

    public IncomeType? IncomeType { get; private set; }

    public int? UsualIncomeDay { get; private set; }

    public Guid? IncomeRecurringTransactionId { get; private set; }

    public int? DependentsCount { get; private set; }

    public decimal? DeclaredEssentialExpenses { get; private set; }

    public decimal? DeclaredCardMonthlyBill { get; private set; }

    public decimal? DeclaredEmergencyFund { get; private set; }

    public IReadOnlyList<string> Goals => _goals.AsReadOnly();

    public DateTimeOffset? CompletedAt { get; private set; }

    public int Version { get; private set; } = CurrentVersion;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public static OnboardingProfile For(Guid workspaceId) => new() { WorkspaceId = Guard.NotEmpty(workspaceId) };

    public bool IsDone(OnboardingStep step) => _completedSteps.Contains(step.ToString());

    public Result SetIncome(decimal amount, IncomeType type, int day, Guid? recurringId)
    {
        if (!IsAmount(amount) || amount == 0m || !Enum.IsDefined(type))
        {
            return OnboardingErrors.InvalidAmount;
        }

        if (day is < 1 or > 31)
        {
            return OnboardingErrors.InvalidDay;
        }

        DeclaredMonthlyIncome = amount;
        IncomeType = type;
        UsualIncomeDay = day;
        IncomeRecurringTransactionId = recurringId;
        return Advance(OnboardingStep.Income);
    }

    public Result SetExpenses(decimal essentials, int? dependents)
    {
        if (!IsAmount(essentials) || dependents is < 0 or > 30)
        {
            return OnboardingErrors.InvalidAmount;
        }

        DeclaredEssentialExpenses = essentials;
        DependentsCount = dependents;
        return Advance(OnboardingStep.Expenses);
    }

    public Result SetCardBill(decimal? monthlyBill)
    {
        if (monthlyBill is { } bill && !IsAmount(bill))
        {
            return OnboardingErrors.InvalidAmount;
        }

        DeclaredCardMonthlyBill = monthlyBill;
        return Advance(OnboardingStep.Cards);
    }

    public Result SetReserve(decimal? emergencyFund, IReadOnlyCollection<string> goals)
    {
        ArgumentNullException.ThrowIfNull(goals);
        if (emergencyFund is { } fund && !IsAmount(fund) || goals.Any(g => !GoalCodes.Contains(g)))
        {
            return OnboardingErrors.InvalidAmount;
        }

        DeclaredEmergencyFund = emergencyFund;
        _goals = [.. goals.Distinct()];
        return Advance(OnboardingStep.Reserve);
    }

    /// <summary>Conclui (ou pula) uma etapa cujos registros são feitos por outros casos de uso (contas, cartões, dívidas).</summary>
    public Result Advance(OnboardingStep step)
    {
        if (!Enum.IsDefined(step))
        {
            return OnboardingErrors.InvalidStep;
        }

        if (!IsDone(step))
        {
            _completedSteps.Add(step.ToString());
        }

        CurrentStep = Enum.GetValues<OnboardingStep>().Where(s => !IsDone(s)).DefaultIfEmpty(OnboardingStep.Reserve).First();
        return Result.Success();
    }

    /// <summary>Volta ou pula para uma etapa (retomar de onde parou, FIN-094).</summary>
    public Result GoTo(OnboardingStep step)
    {
        if (!Enum.IsDefined(step))
        {
            return OnboardingErrors.InvalidStep;
        }

        CurrentStep = step;
        return Result.Success();
    }

    public void Complete(DateTimeOffset now)
    {
        var first = CompletedAt is null;
        CompletedAt ??= now;
        if (first)
        {
            Raise(new OnboardingCompleted(WorkspaceId, now));
        }
    }

    private static bool IsAmount(decimal value) => value >= 0m && value <= MaxAmount && decimal.Round(value, 2) == value;
}

[DomainEventName("onboarding.completed.v1")]
public sealed record OnboardingCompleted(Guid WorkspaceId, DateTimeOffset OccurredAt) : IWorkspaceEvent;

public enum SnapshotKind
{
    Onboarding,
    Manual,

    /// <summary>Fechamento mensal da saúde financeira (T-201): <c>Metrics</c> guarda os 8 indicadores, não um diagnóstico.</summary>
    Monthly,
}

/// <summary>
/// Retrato financeiro imutável por data (docs/09 <c>wealth.financial_snapshots</c>): números do diagnóstico e o
/// resultado completo em JSON, com a versão do engine. Um por (data, tipo); refazer no mesmo dia substitui.
/// </summary>
public sealed class FinancialSnapshot : Entity, IWorkspaceOwned
{
    private FinancialSnapshot()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public DateOnly SnapshotDate { get; private set; }

    public SnapshotKind Kind { get; private set; }

    public decimal CashBalance { get; private set; }

    public decimal MonthlyIncome { get; private set; }

    public decimal MonthlyExpenses { get; private set; }

    public decimal DebtTotal { get; private set; }

    /// <summary>Patrimônio no fechamento mensal (BR-NW-006); nulo nos retratos de diagnóstico.</summary>
    public decimal? TotalAssets { get; private set; }

    public decimal? TotalLiabilities { get; private set; }

    public decimal? NetWorth { get; private set; }

    /// <summary>Etapa atual do plano de recuperação no fechamento (1 a 7; nulo quando todas concluídas ou sem cálculo).</summary>
    public short? RecoveryStep { get; private set; }

    public string Metrics { get; private set; } = "{}";

    public string EngineVersion { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static FinancialSnapshot Create(Guid workspaceId, DateOnly date, SnapshotKind kind, DateTimeOffset now)
        => new() { WorkspaceId = Guard.NotEmpty(workspaceId), SnapshotDate = date, Kind = kind, CreatedAt = now };

    public void Fill(decimal cashBalance, decimal monthlyIncome, decimal monthlyExpenses, decimal debtTotal, string metrics, string engineVersion, DateTimeOffset now)
    {
        CashBalance = cashBalance;
        MonthlyIncome = monthlyIncome;
        MonthlyExpenses = monthlyExpenses;
        DebtTotal = debtTotal;
        Metrics = metrics;
        EngineVersion = engineVersion;
        CreatedAt = now;
    }

    public void FillRecovery(int? step) => RecoveryStep = step is null ? null : (short)step.Value;

    public void FillNetWorth(decimal assets, decimal liabilities)
    {
        TotalAssets = assets;
        TotalLiabilities = liabilities;
        NetWorth = assets - liabilities;
    }
}

public static class OnboardingErrors
{
    public static readonly Error InvalidAmount = Error.Validation("Onboarding.InvalidAmount", "Informe valores de zero ou mais, com até 2 casas decimais.");
    public static readonly Error InvalidDay = Error.Validation("Onboarding.InvalidDay", "Dia de 1 a 31.");
    public static readonly Error InvalidStep = Error.Validation("Onboarding.InvalidStep", "Etapa inválida.");
    public static readonly Error NoDiagnosis = Error.NotFound("Onboarding.NoDiagnosis", "Ainda não há diagnóstico. Responda o perfil financeiro para gerar o primeiro.");
}

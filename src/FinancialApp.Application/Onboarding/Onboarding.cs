using System.Text.Json;
using System.Text.Json.Serialization;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Recurring;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Onboarding;

// ---------- Perfil financeiro (FIN-094) ----------

public sealed record OnboardingView(
    OnboardingStep CurrentStep,
    IReadOnlyList<OnboardingStep> CompletedSteps,
    decimal? DeclaredMonthlyIncome,
    IncomeType? IncomeType,
    int? UsualIncomeDay,
    Guid? IncomeAccountId,
    int? DependentsCount,
    decimal? DeclaredEssentialExpenses,
    decimal? DeclaredCardMonthlyBill,
    decimal? DeclaredEmergencyFund,
    IReadOnlyList<string> Goals,
    DateTimeOffset? CompletedAt,
    int AccountCount,
    int CardCount,
    int DebtCount,
    DateOnly Today,
    bool CanManage);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetOnboardingQuery : IQuery<Result<OnboardingView>>;

/// <summary>Renda cria (ou atualiza) a recorrência de receita "Salário" no dia informado (FIN-094). Variável ou mista fica como valor estimado.</summary>
[RequiresPermission(Permission.SettingsManage)]
public sealed record SaveIncomeStepCommand(decimal MonthlyIncome, IncomeType IncomeType, int Day, Guid AccountId) : ICommand<Result>;

[RequiresPermission(Permission.SettingsManage)]
public sealed record SaveExpensesStepCommand(decimal EssentialExpenses, int? DependentsCount) : ICommand<Result>;

[RequiresPermission(Permission.SettingsManage)]
public sealed record SaveCardsStepCommand(decimal? MonthlyBill) : ICommand<Result>;

[RequiresPermission(Permission.SettingsManage)]
public sealed record SaveReserveStepCommand(decimal? EmergencyFund, IReadOnlyList<string> Goals) : ICommand<Result>;

/// <summary>Conclui ou pula uma etapa cujos registros vêm de outros casos de uso (contas, cartões, dívidas).</summary>
[RequiresPermission(Permission.SettingsManage)]
public sealed record AdvanceOnboardingCommand(OnboardingStep Step) : ICommand<Result>;

[RequiresPermission(Permission.SettingsManage)]
public sealed record GoToOnboardingStepCommand(OnboardingStep Step) : ICommand<Result>;

/// <summary>Fecha o perfil, gera o diagnóstico inicial e registra <c>OnboardingCompleted</c> (FIN-096).</summary>
[RequiresPermission(Permission.SettingsManage)]
public sealed record FinishOnboardingCommand : ICommand<Result<DiagnosisView>>;

public sealed class SaveIncomeStepValidator : AbstractValidator<SaveIncomeStepCommand>
{
    public SaveIncomeStepValidator()
    {
        RuleFor(x => x.MonthlyIncome).GreaterThan(0m).WithMessage("Informe a renda mensal.");
        RuleFor(x => x.Day).InclusiveBetween(1, 31).WithMessage("Dia de recebimento de 1 a 31.");
        RuleFor(x => x.IncomeType).IsInEnum();
        RuleFor(x => x.AccountId).NotEmpty().WithMessage("Escolha a conta onde a renda cai.");
    }
}

public sealed class SaveExpensesStepValidator : AbstractValidator<SaveExpensesStepCommand>
{
    public SaveExpensesStepValidator()
    {
        RuleFor(x => x.EssentialExpenses).GreaterThanOrEqualTo(0m).WithMessage("Informe as despesas essenciais.");
        RuleFor(x => x.DependentsCount).InclusiveBetween(0, 30).When(x => x.DependentsCount is not null);
    }
}

public sealed class OnboardingQueryHandler(IAppDbContext db, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetOnboardingQuery, Result<OnboardingView>>
{
    public async Task<Result<OnboardingView>> Handle(GetOnboardingQuery query, CancellationToken cancellationToken)
    {
        var profile = await db.Set<OnboardingProfile>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        Guid? incomeAccount = profile?.IncomeRecurringTransactionId is { } recurringId
            ? await db.Set<RecurringTransaction>().Where(r => r.Id == recurringId).Select(r => r.AccountId).SingleOrDefaultAsync(cancellationToken)
            : null;
        return new OnboardingView(
            profile?.CurrentStep ?? OnboardingStep.Accounts,
            [.. Enum.GetValues<OnboardingStep>().Where(s => profile?.IsDone(s) == true)],
            profile?.DeclaredMonthlyIncome,
            profile?.IncomeType,
            profile?.UsualIncomeDay,
            incomeAccount,
            profile?.DependentsCount,
            profile?.DeclaredEssentialExpenses,
            profile?.DeclaredCardMonthlyBill,
            profile?.DeclaredEmergencyFund,
            profile?.Goals ?? [],
            profile?.CompletedAt,
            await db.Set<Account>().CountAsync(a => a.Status == AccountStatus.Active, cancellationToken),
            await db.Set<CreditCard>().CountAsync(c => c.Status == CreditCardStatus.Active, cancellationToken),
            await db.Set<Debt>().CountAsync(d => d.Status == DebtStatus.Active, cancellationToken),
            await workspaceClock.TodayAsync(cancellationToken),
            membership.Role is { } role && RolePermissions.Allows(role, Permission.SettingsManage));
    }
}

public sealed class OnboardingCommandHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    IAuditService audit,
    TimeProvider clock,
    WorkspaceClock workspaceClock,
    DiagnosisService diagnosis,
    ICommandHandler<CreateRecurringCommand, Result<Guid>> createRecurring,
    ICommandHandler<UpdateRecurringCommand, Result> updateRecurring)
    : ICommandHandler<SaveIncomeStepCommand, Result>,
      ICommandHandler<SaveExpensesStepCommand, Result>,
      ICommandHandler<SaveCardsStepCommand, Result>,
      ICommandHandler<SaveReserveStepCommand, Result>,
      ICommandHandler<AdvanceOnboardingCommand, Result>,
      ICommandHandler<GoToOnboardingStepCommand, Result>,
      ICommandHandler<FinishOnboardingCommand, Result<DiagnosisView>>
{
    public const string SalaryCategoryKey = "income.salario.salario";

    public async Task<Result> Handle(SaveIncomeStepCommand command, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(cancellationToken);
        var category = await db.Set<Category>().Where(c => c.SystemKey == SalaryCategoryKey && !c.Archived).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken);
        if (category is null)
        {
            return TransactionErrors.CategoryNotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var fields = new RecurringFields(
            TransactionType.Income,
            "Salário",
            command.MonthlyIncome,
            command.IncomeType != IncomeType.Fixed,
            category.Value,
            command.AccountId,
            null,
            RecurrenceFrequency.Monthly,
            1,
            NextOn(today, command.Day));

        // Já existe a recorrência criada pelo perfil e ainda ativa: atualiza "todas" em vez de duplicar.
        var existing = profile.IncomeRecurringTransactionId is { } id
            && await db.Set<RecurringTransaction>().AnyAsync(r => r.Id == id && r.Status == RecurringStatus.Active, cancellationToken)
            ? id
            : (Guid?)null;
        Guid recurringId;
        if (existing is { } current)
        {
            // Mesmo dia: mantém o início da série (o histórico continua); dia novo: a série recomeça no próximo recebimento.
            var start = await StartOfAsync(current, fields.StartDate, cancellationToken);
            var updated = await updateRecurring.Handle(new UpdateRecurringCommand(current, fields with { StartDate = start.Day == fields.StartDate.Day ? start : fields.StartDate }), cancellationToken);
            if (updated.IsFailure)
            {
                return updated;
            }

            recurringId = current;
        }
        else
        {
            var created = await createRecurring.Handle(new CreateRecurringCommand(fields), cancellationToken);
            if (created.IsFailure)
            {
                return created.Error;
            }

            recurringId = created.Value;
        }

        profile = await LoadAsync(cancellationToken);
        return await SaveAsync(profile, profile.SetIncome(command.MonthlyIncome, command.IncomeType, command.Day, recurringId), "onboarding.income-saved", cancellationToken);
    }

    public async Task<Result> Handle(SaveExpensesStepCommand command, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(cancellationToken);
        return await SaveAsync(profile, profile.SetExpenses(command.EssentialExpenses, command.DependentsCount), null, cancellationToken);
    }

    public async Task<Result> Handle(SaveCardsStepCommand command, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(cancellationToken);
        return await SaveAsync(profile, profile.SetCardBill(command.MonthlyBill), null, cancellationToken);
    }

    public async Task<Result> Handle(SaveReserveStepCommand command, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(cancellationToken);
        return await SaveAsync(profile, profile.SetReserve(command.EmergencyFund, command.Goals ?? []), null, cancellationToken);
    }

    public async Task<Result> Handle(AdvanceOnboardingCommand command, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(cancellationToken);
        return await SaveAsync(profile, profile.Advance(command.Step), null, cancellationToken);
    }

    public async Task<Result> Handle(GoToOnboardingStepCommand command, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(cancellationToken);
        return await SaveAsync(profile, profile.GoTo(command.Step), null, cancellationToken);
    }

    public async Task<Result<DiagnosisView>> Handle(FinishOnboardingCommand command, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(cancellationToken);
        profile.Complete(clock.GetUtcNow());
        var view = await diagnosis.GenerateAsync(SnapshotKind.Onboarding, cancellationToken);
        await audit.RecordAsync(new AuditEntry("onboarding.completed", nameof(OnboardingProfile), profile.Id), cancellationToken);
        return view;
    }

    /// <summary>Próxima data com o dia informado a partir de hoje (dia 31 vira o último dia em meses curtos).</summary>
    internal static DateOnly NextOn(DateOnly today, int day)
    {
        var month = YearMonth.From(today);
        var candidate = month.DayClamped(day);
        return candidate >= today ? candidate : month.AddMonths(1).DayClamped(day);
    }

    private async Task<DateOnly> StartOfAsync(Guid recurringId, DateOnly fallback, CancellationToken cancellationToken) =>
        await db.Set<RecurringTransaction>().Where(r => r.Id == recurringId).Select(r => (DateOnly?)r.StartDate).SingleOrDefaultAsync(cancellationToken) ?? fallback;

    private async Task<OnboardingProfile> LoadAsync(CancellationToken cancellationToken)
    {
        var profile = await db.Set<OnboardingProfile>().SingleOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            profile = OnboardingProfile.For(tenant.WorkspaceId);
            db.Set<OnboardingProfile>().Add(profile);
        }

        return profile;
    }

    private async Task<Result> SaveAsync(OnboardingProfile profile, Result change, string? auditAction, CancellationToken cancellationToken)
    {
        if (change.IsFailure)
        {
            return change;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (auditAction is not null)
        {
            await audit.RecordAsync(new AuditEntry(auditAction, nameof(OnboardingProfile), profile.Id), cancellationToken);
        }

        return Result.Success();
    }
}

// ---------- Diagnóstico v0 (FIN-096) ----------

public sealed record IndicatorView(HealthIndicatorCode Code, string Name, decimal? Value, HealthClassification Classification, string Explanation, IReadOnlyDictionary<string, decimal> Inputs);

public sealed record PriorityView(RecoveryStep Step, string Title, string Reason, string? Link);

public sealed record DiagnosisLine(string Code, string Label, string Operator, decimal? Amount);

public sealed record DiagnosisView(
    DateOnly Date,
    FinancialStage Stage,
    string StageName,
    decimal MonthlyIncome,
    DataSource IncomeSource,
    decimal EssentialExpenses,
    DataSource EssentialSource,
    decimal CardMonthlyBill,
    decimal DebtService,
    decimal FreeMargin,
    decimal CommittedRatio,
    bool FlowCommitted,
    IReadOnlyList<IndicatorView> Indicators,
    IReadOnlyList<PriorityView> Priorities,
    IReadOnlyList<DiagnosisLine> Explanation,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Assumptions,
    string EngineVersion);

/// <summary>Diagnóstico gravado: o mais recente ou, com <paramref name="SnapshotId"/>, um do histórico (só leitura).</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetDiagnosisQuery(Guid? SnapshotId = null) : IQuery<Result<DiagnosisView>>;

/// <summary>"Estou avançando?": diagnósticos anteriores, do mais recente ao mais antigo, com a variação em relação ao anterior.</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetDiagnosisHistoryQuery : IQuery<Result<IReadOnlyList<DiagnosisHistoryItem>>>;

/// <summary>
/// Um diagnóstico do histórico. As variações comparam com o diagnóstico imediatamente anterior (nulas no primeiro):
/// <c>FreeMarginChange</c> em reais, <c>CommittedRatioChange</c> em fração (−0,05 = 5 pontos a menos) e
/// <c>StageChange</c> em fases avançadas (positivo) ou recuadas (negativo).
/// </summary>
public sealed record DiagnosisHistoryItem(
    Guid Id,
    DateTimeOffset CreatedAt,
    DateOnly Date,
    SnapshotKind Kind,
    FinancialStage Stage,
    string StageName,
    decimal MonthlyIncome,
    decimal FreeMargin,
    decimal CommittedRatio,
    decimal DebtTotal,
    decimal? FreeMarginChange,
    decimal? CommittedRatioChange,
    int? StageChange);

/// <summary>Recalcula com os dados de hoje e grava um novo retrato; os anteriores ficam no histórico.</summary>
[RequiresPermission(Permission.SettingsManage)]
public sealed record RefreshDiagnosisCommand : ICommand<Result<DiagnosisView>>;

/// <summary>
/// Monta as entradas do diagnóstico: valores declarados no perfil têm prioridade (dado do usuário, BR-RES-002);
/// sem eles, usa o que está registrado (recorrências normalizadas para o mês, fatura atual, dívidas, cartões).
/// </summary>
public sealed class DiagnosisService(IAppDbContext db, ITenantContext tenant, WorkspaceClock workspaceClock, InvoiceLedger ledger, TimeProvider clock)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static readonly DiagnosticEngine Engine = new();

    public async Task<DiagnosisView> GenerateAsync(SnapshotKind kind, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var input = await BuildAsync(today, cancellationToken);
        var result = Engine.Calculate(input);
        var view = ToView(today, input, result);

        var movements = await AccountBalances.ComputeAsync(db, today, today, cancellationToken);
        var accounts = await db.Set<Account>().AsNoTracking().Where(a => a.Status == AccountStatus.Active && a.IncludeInTotal).ToListAsync(cancellationToken);
        var cash = accounts.Sum(a => AccountBalances.For(a, movements).Current);

        var now = clock.GetUtcNow();
        // Cada atualização é um retrato novo: o histórico mostra a evolução (inclusive várias no mesmo dia).
        var snapshot = FinancialSnapshot.Create(tenant.WorkspaceId, today, kind, now);
        db.Set<FinancialSnapshot>().Add(snapshot);

        snapshot.Fill(cash, input.MonthlyIncome, input.EssentialExpenses + input.CardMonthlyBill + input.DebtService, input.DebtBalance, JsonSerializer.Serialize(view, Json), result.Version.ToString(), now);
        await db.SaveChangesAsync(cancellationToken);
        return view;
    }

    public async Task<DiagnosticInput> BuildAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var profile = await db.Set<OnboardingProfile>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);

        // Recorrências ativas normalizadas para o mês.
        var recurring = await db.Set<RecurringTransaction>().AsNoTracking()
            .Where(r => r.Status == RecurringStatus.Active)
            .Join(db.Set<Category>(), r => r.CategoryId, c => c.Id, (r, c) => new { r.Type, Amount = r.Amount.Amount, r.Frequency, r.Interval, r.CustomUnit, c.ExpenseClass, ParentClass = c.ParentId })
            .ToListAsync(cancellationToken);
        var parentClasses = await db.Set<Category>().AsNoTracking().Where(c => c.ParentId == null).ToDictionaryAsync(c => c.Id, c => c.ExpenseClass, cancellationToken);
        var recurringIncome = recurring.Where(r => r.Type == TransactionType.Income).Sum(r => Monthly(r.Amount, r.Frequency, r.Interval, r.CustomUnit));
        var recurringEssentials = recurring
            .Where(r => r.Type == TransactionType.Expense && (r.ExpenseClass ?? (r.ParentClass is { } p ? parentClasses.GetValueOrDefault(p) : null)) == ExpenseClass.Essential)
            .Sum(r => Monthly(r.Amount, r.Frequency, r.Interval, r.CustomUnit));

        var cards = await db.Set<CreditCard>().AsNoTracking().Where(c => c.Status == CreditCardStatus.Active).ToListAsync(cancellationToken);
        var usage = await ledger.UsageAsync(cards, cancellationToken);
        decimal currentBills = 0m;
        foreach (var card in cards)
        {
            var current = InvoiceCycleCalculator.InvoiceFor(today, card.Cycle);
            currentBills += (await ledger.InvoicesAsync(card, today, current.ReferenceMonth, 1, cancellationToken))[0].Total;
        }

        var debts = await db.Set<Debt>().AsNoTracking().Include(d => d.Payments).Where(d => d.Status == DebtStatus.Active).ToListAsync(cancellationToken);
        var overdueBills = await db.Set<Transaction>().AnyAsync(t => t.Status == TransactionStatus.Pending && t.Type == TransactionType.Expense && t.AccountId != null && t.Date < today, cancellationToken);

        return new DiagnosticInput(
            tenant.WorkspaceId,
            today,
            Money.DefaultCurrency,
            profile?.DeclaredMonthlyIncome ?? recurringIncome,
            profile?.DeclaredMonthlyIncome is null ? DataSource.Registered : DataSource.Declared,
            profile?.DeclaredEssentialExpenses ?? recurringEssentials,
            profile?.DeclaredEssentialExpenses is null ? DataSource.Registered : DataSource.Declared,
            profile?.DeclaredCardMonthlyBill ?? currentBills,
            debts.Sum(d => d.MonthlyPayment),
            debts.Sum(d => d.CurrentBalance.Amount),
            cards.Count == 0 ? null : cards.Sum(c => c.CreditLimit.Amount),
            cards.Sum(c => Math.Max(usage[c.Id].Used, 0m)),
            profile?.DeclaredEmergencyFund,
            await db.Set<Account>().AnyAsync(a => a.Status == AccountStatus.Active, cancellationToken),
            overdueBills || debts.Any(d => d.DelinquencyOn(today).IsDelinquent),
            debts.Any(d => d.Type is DebtType.CreditCard or DebtType.Overdraft || d.MonthlyRate >= 0.03m));
    }

    /// <summary>Valor mensal equivalente de uma recorrência (semanal × 52 / 12, trimestral ÷ 3, anual ÷ 12).</summary>
    internal static decimal Monthly(decimal amount, RecurrenceFrequency frequency, int interval, RecurrenceUnit? unit)
    {
        var every = Math.Max(interval, 1);
        var perMonth = (frequency, unit) switch
        {
            (RecurrenceFrequency.Weekly, _) => 52m / 12m / every,
            (RecurrenceFrequency.Monthly, _) => 1m / every,
            (RecurrenceFrequency.Quarterly, _) => 1m / 3m / every,
            (RecurrenceFrequency.Yearly, _) => 1m / 12m / every,
            (_, RecurrenceUnit.Day) => 365m / 12m / every,
            (_, RecurrenceUnit.Week) => 52m / 12m / every,
            _ => 1m / every,
        };
        return Math.Round(amount * perMonth, 2, MidpointRounding.AwayFromZero);
    }

    private static DiagnosisView ToView(DateOnly today, DiagnosticInput input, FinancialApp.Domain.Engines.EngineResult<DiagnosticResult> result) => new(
        today,
        result.Value.Stage,
        DiagnosticEngine.StageName(result.Value.Stage),
        input.MonthlyIncome,
        input.IncomeSource,
        input.EssentialExpenses,
        input.EssentialSource,
        input.CardMonthlyBill,
        input.DebtService,
        result.Value.FreeMargin,
        result.Value.CommittedRatio,
        result.Value.FlowCommitted,
        [.. result.Value.Indicators.Select(i => new IndicatorView(i.Code, IndicatorName(i.Code), i.Value, i.Classification, i.Explanation, i.Inputs))],
        [.. result.Value.Priorities.Select(p => new PriorityView(p.Step, p.Title, p.Reason, LinkFor(p.Step)))],
        [.. result.Explanation.Steps.Select(s => new DiagnosisLine(s.Code, s.Label, s.Operator.ToString(), s.Amount))],
        [.. result.Warnings.Select(w => w.Message)],
        [.. result.Assumptions.Select(a => a.Description)],
        result.Version.ToString());

    private static string IndicatorName(HealthIndicatorCode code) => code switch
    {
        HealthIndicatorCode.CashFlowMargin => "Sobra no mês",
        HealthIndicatorCode.DebtServiceRatio => "Peso das parcelas na renda",
        HealthIndicatorCode.CreditCardUtilization => "Uso do limite dos cartões",
        _ => "Reserva de emergência",
    };

    private static string? LinkFor(RecoveryStep step) => step switch
    {
        RecoveryStep.StabilizeCashFlow => "lancamentos",
        RecoveryStep.EliminateDeficit => "orcamento",
        RecoveryStep.ExpensiveDebts or RecoveryStep.OtherDebts => "dividas/planejar",
        RecoveryStep.MinimumReserve or RecoveryStep.FullReserve => "fluxo-de-caixa",
        _ => null,
    };
}

public sealed class DiagnosisHandlers(IAppDbContext db, DiagnosisService diagnosis)
    : IQueryHandler<GetDiagnosisQuery, Result<DiagnosisView>>,
      IQueryHandler<GetDiagnosisHistoryQuery, Result<IReadOnlyList<DiagnosisHistoryItem>>>,
      ICommandHandler<RefreshDiagnosisCommand, Result<DiagnosisView>>
{
    /// <summary>Limite do histórico exibido (os mais recentes).</summary>
    public const int HistoryLimit = 60;

    public async Task<Result<DiagnosisView>> Handle(GetDiagnosisQuery query, CancellationToken cancellationToken)
    {
        // Diagnósticos; os fechamentos mensais da saúde financeira têm outro formato.
        var snapshots = db.Set<FinancialSnapshot>().AsNoTracking().Where(s => s.Kind != SnapshotKind.Monthly);
        var metrics = query.SnapshotId is { } id
            ? await snapshots.Where(s => s.Id == id).Select(s => s.Metrics).FirstOrDefaultAsync(cancellationToken)
            : await snapshots.OrderByDescending(s => s.CreatedAt).Select(s => s.Metrics).FirstOrDefaultAsync(cancellationToken);
        return metrics is null ? OnboardingErrors.NoDiagnosis : JsonSerializer.Deserialize<DiagnosisView>(metrics, DiagnosisService.Json)!;
    }

    public async Task<Result<IReadOnlyList<DiagnosisHistoryItem>>> Handle(GetDiagnosisHistoryQuery query, CancellationToken cancellationToken)
    {
        // Um a mais que o limite: o último exibido ainda tem com quem comparar.
        var rows = await db.Set<FinancialSnapshot>().AsNoTracking()
            .Where(s => s.Kind != SnapshotKind.Monthly)
            .OrderByDescending(s => s.CreatedAt)
            .Take(HistoryLimit + 1)
            .Select(s => new { s.Id, s.CreatedAt, s.SnapshotDate, s.Kind, s.DebtTotal, s.Metrics })
            .ToListAsync(cancellationToken);

        var views = rows.Select(r => (Row: r, View: JsonSerializer.Deserialize<DiagnosisView>(r.Metrics, DiagnosisService.Json)!)).ToList();
        var items = new List<DiagnosisHistoryItem>();
        for (var i = 0; i < Math.Min(views.Count, HistoryLimit); i++)
        {
            var (row, view) = views[i];
            var previous = i + 1 < views.Count ? views[i + 1].View : null;
            items.Add(new DiagnosisHistoryItem(
                row.Id,
                row.CreatedAt,
                row.SnapshotDate,
                row.Kind,
                view.Stage,
                view.StageName,
                view.MonthlyIncome,
                view.FreeMargin,
                view.CommittedRatio,
                row.DebtTotal,
                previous is null ? null : view.FreeMargin - previous.FreeMargin,
                previous is null ? null : view.CommittedRatio - previous.CommittedRatio,
                previous is null ? null : (int)view.Stage - (int)previous.Stage));
        }

        return items;
    }

    public async Task<Result<DiagnosisView>> Handle(RefreshDiagnosisCommand command, CancellationToken cancellationToken) =>
        await diagnosis.GenerateAsync(SnapshotKind.Manual, cancellationToken);
}

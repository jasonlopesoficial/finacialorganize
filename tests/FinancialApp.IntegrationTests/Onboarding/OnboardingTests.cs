using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Dashboard;
using FinancialApp.Application.Debts;
using FinancialApp.Application.Onboarding;
using FinancialApp.Application.Recurring;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Onboarding;

public sealed class OnboardingTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 3, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private Workspace _family = null!;
    private Dictionary<string, Guid> _categories = null!;
    private Guid _itau;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member));
        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 2000m, new DateOnly(2026, 10, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin094_income_creates_salary_recurrence_and_updates_it_without_duplicating()
    {
        await using var scope = Owner();

        (await scope.HandleAsync<SaveIncomeStepCommand, Result>(new SaveIncomeStepCommand(5000m, IncomeType.Fixed, 5, _itau))).IsSuccess.ShouldBeTrue();

        await using (var read = db.CreateContext(_family.Id))
        {
            var salary = await read.Set<RecurringTransaction>().SingleAsync(TestContext.Current.CancellationToken);
            salary.Description.ShouldBe("Salário");
            salary.Amount.Amount.ShouldBe(5000m);
            salary.StartDate.ShouldBe(new DateOnly(2026, 10, 5));
            salary.Frequency.ShouldBe(RecurrenceFrequency.Monthly);
            salary.IsEstimatedAmount.ShouldBeFalse();
            salary.CategoryId.ShouldBe(_categories["income.salario.salario"]);
        }

        await scope.HandleAsync<SaveIncomeStepCommand, Result>(new SaveIncomeStepCommand(5200m, IncomeType.Mixed, 5, _itau));

        await using var after = db.CreateContext(_family.Id);
        var only = await after.Set<RecurringTransaction>().SingleAsync(TestContext.Current.CancellationToken);
        only.Amount.Amount.ShouldBe(5200m);
        only.IsEstimatedAmount.ShouldBeTrue("renda mista é estimada");
        var view = (await QueryAsync(scope, new GetOnboardingQuery())).Value;
        view.DeclaredMonthlyIncome.ShouldBe(5200m);
        view.IncomeAccountId.ShouldBe(_itau);
    }

    [Fact]
    public async Task Fin094_resume_from_where_it_stopped()
    {
        await using (var scope = Owner())
        {
            await scope.HandleAsync<AdvanceOnboardingCommand, Result>(new AdvanceOnboardingCommand(OnboardingStep.Accounts));
            await scope.HandleAsync<SaveIncomeStepCommand, Result>(new SaveIncomeStepCommand(5000m, IncomeType.Fixed, 5, _itau));
            await scope.HandleAsync<SaveExpensesStepCommand, Result>(new SaveExpensesStepCommand(3000m, 2));
        }

        await using var later = Owner();
        var view = (await QueryAsync(later, new GetOnboardingQuery())).Value;
        view.CurrentStep.ShouldBe(OnboardingStep.Cards);
        view.CompletedSteps.ShouldBe([OnboardingStep.Accounts, OnboardingStep.Income, OnboardingStep.Expenses]);
        view.DependentsCount.ShouldBe(2);

        await later.HandleAsync<GoToOnboardingStepCommand, Result>(new GoToOnboardingStepCommand(OnboardingStep.Income));
        (await QueryAsync(later, new GetOnboardingQuery())).Value.CurrentStep.ShouldBe(OnboardingStep.Income);
    }

    [Fact]
    public async Task Fin096_flow_committed_fixture_is_persisted_and_completes_checklist()
    {
        await using var scope = Owner();
        await scope.HandleAsync<SaveIncomeStepCommand, Result>(new SaveIncomeStepCommand(5000m, IncomeType.Fixed, 5, _itau));
        await scope.HandleAsync<SaveExpensesStepCommand, Result>(new SaveExpensesStepCommand(3000m, null));
        await scope.HandleAsync<SaveCardsStepCommand, Result>(new SaveCardsStepCommand(1200m));
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(new DebtFields("Banco X", DebtType.PersonalLoan, 2.5m, RatePeriod.Monthly, AmortizationSystem.Price, 700m, null, 15), 8000m));
        await scope.HandleAsync<SaveReserveStepCommand, Result>(new SaveReserveStepCommand(500m, ["debts", "reserve"]));

        var diagnosis = (await scope.HandleAsync<FinishOnboardingCommand, Result<DiagnosisView>>(new FinishOnboardingCommand())).Value;

        diagnosis.FreeMargin.ShouldBe(100m);
        diagnosis.FlowCommitted.ShouldBeTrue();
        diagnosis.CommittedRatio.ShouldBe(0.98m);
        diagnosis.IncomeSource.ShouldBe(DataSource.Declared);
        var margin = diagnosis.Indicators.Single(i => i.Code == HealthIndicatorCode.CashFlowMargin);
        margin.Value.ShouldBe(0.02m);
        margin.Classification.ShouldBe(HealthClassification.Attention);
        diagnosis.Indicators.Single(i => i.Code == HealthIndicatorCode.DebtServiceRatio).Value.ShouldBe(0.14m);
        diagnosis.Indicators.Single(i => i.Code == HealthIndicatorCode.EmergencyFundCoverage).Classification.ShouldBe(HealthClassification.Critical);
        diagnosis.Priorities.Select(p => p.Step).ShouldBe([RecoveryStep.EliminateDeficit, RecoveryStep.MinimumReserve, RecoveryStep.OtherDebts]);
        diagnosis.Assumptions.ShouldContain(a => a.StartsWith("Diagnóstico baseado nas informações declaradas"));
        diagnosis.EngineVersion.ShouldBe("DiagnosticV0/1.0");

        (await QueryAsync(scope, new GetDiagnosisQuery())).Value.FreeMargin.ShouldBe(100m);
        var dashboard = (await QueryAsync(scope, new GetDashboardQuery())).Value;
        dashboard.Checklist.Items.Single(i => i.Item == FinancialApp.Domain.Onboarding.ChecklistItem.FinancialProfile).State.ShouldBe(ChecklistItemState.Done);
        dashboard.Checklist.Items.Single(i => i.Item == FinancialApp.Domain.Onboarding.ChecklistItem.ReceiveDiagnosis).State.ShouldBe(ChecklistItemState.Done);
        dashboard.Diagnosis!.FirstPriority.ShouldBe("Abrir espaço no orçamento");

        await using var read = db.CreateContext(_family.Id);
        var snapshot = await read.Set<FinancialSnapshot>().SingleAsync(TestContext.Current.CancellationToken);
        snapshot.Kind.ShouldBe(SnapshotKind.Onboarding);
        snapshot.MonthlyIncome.ShouldBe(5000m);
        snapshot.MonthlyExpenses.ShouldBe(4900m);
        snapshot.DebtTotal.ShouldBe(8000m);
        (await read.Set<OnboardingProfile>().SingleAsync(TestContext.Current.CancellationToken)).CompletedAt.ShouldNotBeNull();
        await using var audit = db.CreateContext();
        (await audit.AuditLogs.AnyAsync(a => a.Action == "onboarding.completed", TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task Without_declared_values_uses_registered_recurrences_and_each_refresh_is_kept()
    {
        await using var scope = Owner();
        await Recurring(scope, TransactionType.Income, "Salário", 6000m, _categories["income.salario.salario"], RecurrenceFrequency.Monthly);
        await Recurring(scope, TransactionType.Expense, "Aluguel", 1800m, _categories["expense.moradia.aluguel"], RecurrenceFrequency.Monthly);
        await Recurring(scope, TransactionType.Expense, "IPTU", 300m, _categories["expense.moradia.iptu"], RecurrenceFrequency.Quarterly);
        await Recurring(scope, TransactionType.Expense, "Streaming", 50m, _categories["expense.assinaturas.streaming_de_video"], RecurrenceFrequency.Monthly);

        var first = (await scope.HandleAsync<RefreshDiagnosisCommand, Result<DiagnosisView>>(new RefreshDiagnosisCommand())).Value;
        await scope.HandleAsync<RefreshDiagnosisCommand, Result<DiagnosisView>>(new RefreshDiagnosisCommand());

        first.MonthlyIncome.ShouldBe(6000m);
        first.IncomeSource.ShouldBe(DataSource.Registered);
        first.EssentialExpenses.ShouldBe(1900m, "aluguel + IPTU trimestral ÷ 3; streaming não é essencial");
        await using var read = db.CreateContext(_family.Id);
        (await read.Set<FinancialSnapshot>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(2, "cada atualização vira um registro do histórico, mesmo no mesmo dia");
    }

    [Fact]
    public async Task History_lists_every_update_newest_first_with_changes_and_opens_old_ones()
    {
        await using var scope = Owner();
        await Recurring(scope, TransactionType.Income, "Salário", 6000m, _categories["income.salario.salario"], RecurrenceFrequency.Monthly);
        var rent = (await Recurring(scope, TransactionType.Expense, "Aluguel", 3000m, _categories["expense.moradia.aluguel"], RecurrenceFrequency.Monthly)).Value;
        var first = (await scope.HandleAsync<RefreshDiagnosisCommand, Result<DiagnosisView>>(new RefreshDiagnosisCommand())).Value;

        // Mudou a vida: aluguel menor. Novo diagnóstico uma hora depois, no mesmo dia.
        _clock.Advance(TimeSpan.FromHours(1));
        (await scope.HandleAsync<DeleteRecurringCommand, Result>(new DeleteRecurringCommand(rent))).IsSuccess.ShouldBeTrue();
        await Recurring(scope, TransactionType.Expense, "Aluguel novo", 2400m, _categories["expense.moradia.aluguel"], RecurrenceFrequency.Monthly);
        var second = (await scope.HandleAsync<RefreshDiagnosisCommand, Result<DiagnosisView>>(new RefreshDiagnosisCommand())).Value;

        var history = (await QueryAsync(scope, new GetDiagnosisHistoryQuery())).Value;
        history.Count.ShouldBe(2);
        history[0].CreatedAt.ShouldBeGreaterThan(history[1].CreatedAt, "mais recente primeiro");
        history[0].FreeMargin.ShouldBe(second.FreeMargin);
        history[0].FreeMarginChange.ShouldBe(second.FreeMargin - first.FreeMargin);
        history[0].FreeMarginChange.ShouldBe(600m, "aluguel caiu de 3.000 para 2.400");
        history[0].CommittedRatioChange.ShouldBe(second.CommittedRatio - first.CommittedRatio);
        history[0].StageChange.ShouldNotBeNull();
        history[1].FreeMarginChange.ShouldBeNull("o primeiro não tem com quem comparar");
        history[1].Kind.ShouldBe(SnapshotKind.Manual);

        // Abrir um diagnóstico antigo devolve os números daquele momento; sem id, o mais recente.
        (await QueryAsync(scope, new GetDiagnosisQuery(history[1].Id))).Value.FreeMargin.ShouldBe(first.FreeMargin);
        (await QueryAsync(scope, new GetDiagnosisQuery())).Value.FreeMargin.ShouldBe(second.FreeMargin);
    }

    [Fact]
    public async Task History_of_another_workspace_is_never_visible()
    {
        Guid foreignSnapshot;
        var stranger = await CreateAsync(_factory, "vizinho@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Casa do vizinho");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            await foreign.HandleAsync<RefreshDiagnosisCommand, Result<DiagnosisView>>(new RefreshDiagnosisCommand());
            foreignSnapshot = (await QueryAsync(foreign, new GetDiagnosisHistoryQuery())).Value.ShouldHaveSingleItem().Id;
        }

        await using var mine = Owner();
        (await QueryAsync(mine, new GetDiagnosisHistoryQuery())).Value.ShouldBeEmpty();
        (await QueryAsync(mine, new GetDiagnosisQuery(foreignSnapshot))).Error.ShouldBe(OnboardingErrors.NoDiagnosis, "id de outro espaço não abre");
    }

    [Fact]
    public async Task Debt_planner_warns_when_budget_uses_all_free_margin()
    {
        await using var scope = Owner();
        await scope.HandleAsync<SaveIncomeStepCommand, Result>(new SaveIncomeStepCommand(5000m, IncomeType.Fixed, 5, _itau));
        await scope.HandleAsync<SaveExpensesStepCommand, Result>(new SaveExpensesStepCommand(3000m, null));
        await scope.HandleAsync<SaveCardsStepCommand, Result>(new SaveCardsStepCommand(1200m));
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(new DebtFields("Banco X", DebtType.PersonalLoan, 2.5m, RatePeriod.Monthly, AmortizationSystem.Price, 700m, null, 15), 8000m));

        (await QueryAsync(scope, new GetDebtPlanQuery(700m))).Value.Base.Warnings.ShouldBeEmpty();
        (await QueryAsync(scope, new GetDebtPlanQuery(800m))).Value.Base.Warnings.ShouldContain(w => w.Contains("não sobra margem para imprevistos"));
    }

    [Fact]
    public async Task Roles_and_isolation()
    {
        await using (var owner = Owner())
        {
            await owner.HandleAsync<FinishOnboardingCommand, Result<DiagnosisView>>(new FinishOnboardingCommand());
        }

        await using (var member = ActingAs.Scope(_factory, _member.Id, _family.Id))
        {
            (await member.HandleAsync<SaveExpensesStepCommand, Result>(new SaveExpensesStepCommand(1m, null))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await member.HandleAsync<RefreshDiagnosisCommand, Result<DiagnosisView>>(new RefreshDiagnosisCommand())).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await QueryAsync(member, new GetDiagnosisQuery())).IsSuccess.ShouldBeTrue();
            (await QueryAsync(member, new GetOnboardingQuery())).Value.CanManage.ShouldBeFalse();
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id);
        (await QueryAsync(foreign, new GetDiagnosisQuery())).Error.ShouldBe(OnboardingErrors.NoDiagnosis);
        (await QueryAsync(foreign, new GetOnboardingQuery())).Value.CompletedAt.ShouldBeNull();
        (await foreign.HandleAsync<SaveIncomeStepCommand, Result>(new SaveIncomeStepCommand(5000m, IncomeType.Fixed, 5, _itau))).IsFailure.ShouldBeTrue("conta de outro espaço");
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private Task<Result<Guid>> Recurring(AsyncServiceScope scope, TransactionType type, string description, decimal amount, Guid category, RecurrenceFrequency frequency) =>
        scope.HandleAsync<CreateRecurringCommand, Result<Guid>>(new CreateRecurringCommand(new RecurringFields(type, description, amount, false, category, _itau, null, frequency, 1, new DateOnly(2026, 10, 10))));

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

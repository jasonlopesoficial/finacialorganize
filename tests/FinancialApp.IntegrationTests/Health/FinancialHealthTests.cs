using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Debts;
using FinancialApp.Application.Health;
using FinancialApp.Application.Onboarding;
using FinancialApp.Application.Recurring;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.Health;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Health;

/// <summary>T-201 (FIN-070, FIN-071): indicadores com dados registrados, fechamento mensal, papéis e isolamento.</summary>
public sealed class FinancialHealthTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _viewer = null!;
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
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_viewer.Id, WorkspaceRole.Viewer));
        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 2000m, new DateOnly(2026, 11, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Indicators_from_three_closed_months_snapshot_once_per_month_and_stay_in_the_workspace()
    {
        // Nov, dez e jan: renda 5.000; aluguel 1.500 (essencial), viagem 500 (não essencial), empréstimo 500 (dívida).
        foreach (var month in new[] { 11, 12, 1 })
        {
            var year = month == 1 ? 2027 : 2026;
            await Paid(TransactionType.Income, "Salário", 5000m, new DateOnly(year, month, 5), "income.salario.salario");
            await Paid(TransactionType.Expense, "Aluguel", 1500m, new DateOnly(year, month, 6), "expense.moradia.aluguel");
            await Paid(TransactionType.Expense, "Viagem", 500m, new DateOnly(year, month, 7), "expense.lazer.viagens");
            await Paid(TransactionType.Expense, "Parcela", 500m, new DateOnly(year, month, 8), "expense.dividas.emprestimos");
        }

        _clock.SetUtcNow(new DateTimeOffset(2027, 2, 10, 15, 0, 0, TimeSpan.Zero));
        await using (var scope = Owner())
        {
            (await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(
                new DebtFields("Banco X", DebtType.PersonalLoan, 2m, RatePeriod.Monthly, AmortizationSystem.Price, 500m, null, 15),
                10_000m))).IsSuccess.ShouldBeTrue();
            (await scope.HandleAsync<CreateRecurringCommand, Result<Guid>>(new CreateRecurringCommand(new RecurringFields(
                TransactionType.Income, "Salário", 5000m, false, _categories["income.salario.salario"], _itau, null, RecurrenceFrequency.Monthly, 1, new DateOnly(2027, 2, 20))))).IsSuccess.ShouldBeTrue();
        }

        FinancialHealthView view;
        await using (var scope = Owner())
        {
            view = (await QueryAsync(scope, new GetFinancialHealthQuery())).Value;
        }

        view.MonthsUsed.ShouldBe(3);
        view.AverageIncome.ShouldBe(5000m);
        view.AverageExpenses.ShouldBe(2500m);
        Value(view, HealthIndicatorCode.SavingsRate).ShouldBe(0.5m);
        Classification(view, HealthIndicatorCode.SavingsRate).ShouldBe(HealthClassification.Excellent);
        Value(view, HealthIndicatorCode.EssentialExpenseRatio).ShouldBe(0.3m, "só o aluguel é essencial");
        Value(view, HealthIndicatorCode.DebtServiceRatio).ShouldBe(0.1m, "500 / 5.000");
        Value(view, HealthIndicatorCode.DebtToIncome).ShouldBe(0.1667m, "10.000 / 60.000");
        Value(view, HealthIndicatorCode.CashFlowMargin).ShouldBe(0.9m, "salário previsto 5.000 − parcela 500 em fevereiro");
        Classification(view, HealthIndicatorCode.EmergencyFundCoverage).ShouldBe(HealthClassification.InsufficientData, "reserva não informada não é inventada");
        Classification(view, HealthIndicatorCode.CreditCardUtilization).ShouldBe(HealthClassification.NotApplicable);
        Classification(view, HealthIndicatorCode.BudgetAdherence).ShouldBe(HealthClassification.InsufficientData);
        view.History.ShouldBeEmpty();
        view.Score.ShouldBeNull("só 5 indicadores com dados: reserva, cartões e orçamento ficam de fora");
        view.ScoreComponents!.Count.ShouldBe(5);
        view.ScoreVersion.ShouldBe("health-score/1.0");

        (await RunJobAsync()).ShouldBe(1);
        (await RunJobAsync()).ShouldBe(0, "um fechamento por mês");

        await using (var scope = Owner())
        {
            var after = (await QueryAsync(scope, new GetFinancialHealthQuery())).Value;
            var point = after.History.ShouldHaveSingleItem();
            point.Month.ShouldBe(new DateOnly(2027, 1, 1));
            point.Values[HealthIndicatorCode.SavingsRate].ShouldBe(0.5m);
            (await QueryAsync(scope, new GetDiagnosisHistoryQuery())).Value.ShouldBeEmpty("fechamento mensal não entra no histórico do diagnóstico");
            (await QueryAsync(scope, new GetDiagnosisQuery(null))).Error.ShouldBe(OnboardingErrors.NoDiagnosis);
        }

        await using (var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id))
        {
            (await QueryAsync(viewer, new GetFinancialHealthQuery())).Value.AverageIncome.ShouldBe(5000m, "o leitor vê os indicadores");
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            var theirs = (await QueryAsync(foreign, new GetFinancialHealthQuery())).Value;
            theirs.MonthsUsed.ShouldBe(0);
            theirs.AverageIncome.ShouldBe(0m);
            theirs.History.ShouldBeEmpty();
            Value(theirs, HealthIndicatorCode.DebtToIncome).ShouldBe(0m, "a dívida da família não aparece");
        }

        await using (var intruder = ActingAs.Scope(_factory, stranger.Id, _family.Id))
        {
            (await QueryAsync(intruder, new GetFinancialHealthQuery())).IsFailure.ShouldBeTrue("quem não é membro não lê a saúde da família");
        }
    }

    private static decimal? Value(FinancialHealthView view, HealthIndicatorCode code) => view.Indicators.Single(i => i.Code == code).Value;

    private static HealthClassification Classification(FinancialHealthView view, HealthIndicatorCode code) => view.Indicators.Single(i => i.Code == code).Classification;

    private async Task Paid(TransactionType type, string description, decimal amount, DateOnly date, string category)
    {
        _clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero));
        await using var scope = Owner();
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(type, description, amount, date, true, _itau, _categories[category]))).IsSuccess.ShouldBeTrue();
    }

    private async Task<int> RunJobAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FinancialHealthSnapshotJob>().RunAsync(TestContext.Current.CancellationToken);
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

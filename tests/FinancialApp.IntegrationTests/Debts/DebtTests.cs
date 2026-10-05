using FinancialApp.Application.Accounts;
using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Debts;
using FinancialApp.Application.Recurring;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Debt;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Debts;

public sealed class DebtTests(PostgresFixture db) : IAsyncLifetime
{
    // 03/10/2026 em Brasília.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 3, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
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
        _member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member), (_viewer.Id, WorkspaceRole.Viewer));
        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 10_000m, new DateOnly(2026, 10, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin053_create_loan_enters_cash_flow_and_is_audited()
    {
        await using var scope = Owner();

        var id = await Loan(scope);

        var overview = (await QueryAsync(scope, new GetDebtsQuery())).Value;
        var debt = overview.Active.Single();
        debt.CurrentBalance.ShouldBe(8000m);
        debt.MonthlyPayment.ShouldBe(827m);
        debt.MonthlyInterestEstimate.ShouldBe(280m);
        debt.NextDueDate.ShouldBe(new DateOnly(2026, 10, 15));
        debt.ProjectedPayoffMonth.ShouldBe(new DateOnly(2027, 10, 1), "R$ 827,00 fica abaixo da Price exata (R$ 827,85): resíduo no 13º mês");
        debt.YearlyRate.ShouldBe(0.51106866m);
        overview.TotalBalance.ShouldBe(8000m);

        var flow = (await QueryAsync(scope, new GetCashFlowQuery(60))).Value;
        flow.Events.Where(e => e.Kind == CashFlowEventKind.LoanInstallment).Select(e => e.Date).ShouldBe([new DateOnly(2026, 10, 15), new DateOnly(2026, 11, 15)]);
        flow.Events.First(e => e.Kind == CashFlowEventKind.LoanInstallment).Description.ShouldBe("Parcela: Banco X");

        await using var context = db.CreateContext();
        (await context.AuditLogs.AnyAsync(a => a.Action == "debts.debt.created" && a.EntityId == id, TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task Fin053_unknown_rate_is_flagged()
    {
        await using var scope = Owner();
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(new DebtFields("Tio João", DebtType.Personal, null, null, AmortizationSystem.None, 200m, null, 10), 1500m));

        var debt = (await QueryAsync(scope, new GetDebtsQuery())).Value.Active.Single();
        debt.HasIncompleteData.ShouldBeTrue();
        (await QueryAsync(scope, new GetDebtPlanQuery())).Value.Assumptions.ShouldContain(a => a.Contains("sem taxa de juros"));
    }

    [Fact]
    public async Task Fin054_payment_with_interest_reduces_balance_and_creates_expense_then_undo()
    {
        await using var scope = Owner();
        var id = await Loan(scope);

        var paymentId = (await scope.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(id, new DateOnly(2026, 10, 3), 827m, null, 280m, DebtPaymentKind.Regular, _itau))).Value;

        var detail = (await QueryAsync(scope, new GetDebtQuery(id))).Value;
        detail.Debt.CurrentBalance.ShouldBe(7453m);
        detail.Debt.RemainingInstallments.ShouldBe(11);
        detail.Debt.NextDueDate.ShouldBe(new DateOnly(2026, 11, 15));
        detail.Debt.ProjectedPayoffMonth.ShouldBe(new DateOnly(2027, 10, 1), "parcela de outubro paga: a previsão começa em novembro");
        var expense = detail.Payments.Single().TransactionId!.Value;
        await using (var read = db.CreateContext(_family.Id))
        {
            var t = await read.Set<Transaction>().SingleAsync(x => x.Id == expense, TestContext.Current.CancellationToken);
            t.Amount.Amount.ShouldBe(827m);
            t.Status.ShouldBe(TransactionStatus.Paid);
            t.CategoryId.ShouldBe(_categories["expense.dividas.emprestimos"]);
            t.Description.ShouldBe("Pagamento: Banco X");
        }

        var flow = (await QueryAsync(scope, new GetCashFlowQuery(30))).Value;
        flow.OpeningBalance.ShouldBe(10_000m - 827m);
        flow.Events.ShouldNotContain(e => e.Kind == CashFlowEventKind.LoanInstallment && e.Date == new DateOnly(2026, 10, 15), "parcela de outubro já paga");

        (await scope.HandleAsync<DeleteDebtPaymentCommand, Result>(new DeleteDebtPaymentCommand(id, paymentId))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetDebtQuery(id))).Value.Debt.CurrentBalance.ShouldBe(8000m);
        await using var after = db.CreateContext(_family.Id);
        (await after.Set<Transaction>().AnyAsync(x => x.Id == expense, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task Fin055_commitment_and_derived_delinquency()
    {
        await using var scope = Owner();
        await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Income, "Salário", 5000m, new DateOnly(2026, 10, 5), false, _itau, _categories["income.salario.salario"]));
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("Consignado", 1.8m, 700m, 20), 6000m, new DateOnly(2026, 8, 25)));

        var overview = (await QueryAsync(scope, new GetDebtsQuery())).Value;

        overview.TotalMonthlyPayments.ShouldBe(700m);
        overview.CommitmentPercent.ShouldBe(14m);
        var debt = overview.Active.Single();
        debt.IsDelinquent.ShouldBeTrue("vencimentos de 20/09 sem pagamento");
        debt.DaysDelinquent.ShouldBe(13);
        overview.DelinquentCount.ShouldBe(1);
        (await QueryAsync(scope, new GetCashFlowQuery(30))).Value.Assumptions.ShouldContain(a => a.Contains("em atraso"));
    }

    [Fact]
    public async Task Fin056_settlement_pays_off()
    {
        await using var scope = Owner();
        var id = (await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("Loja", 0m, 100m, 10), 250m))).Value;

        await scope.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(id, new DateOnly(2026, 10, 3), 250m, Kind: DebtPaymentKind.Settlement));

        var overview = (await QueryAsync(scope, new GetDebtsQuery())).Value;
        overview.Active.ShouldBeEmpty();
        overview.PaidOff.Single().PaidOffOn.ShouldBe(new DateOnly(2026, 10, 3));
        overview.TotalBalance.ShouldBe(0m);
        (await QueryAsync(scope, new GetCashFlowQuery(60))).Value.Events.ShouldNotContain(e => e.Kind == CashFlowEventKind.LoanInstallment);
    }

    [Fact]
    public async Task Fin057_and_058_plan_matches_document_fixture()
    {
        await using var scope = Owner();
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("D1 Cartão", 9m, 350m, 10, DebtType.CreditCard, AmortizationSystem.None), 3000m));
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("D2 Cheque especial", 7.5m, 200m, 10, DebtType.Overdraft, AmortizationSystem.None), 2000m));
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("D3 Empréstimo", 4.5m, 420m, 10), 4000m));
        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("D4 Consignado", 1.8m, 300m, 10, DebtType.PayrollLoan), 6000m));

        var plan = (await QueryAsync(scope, new GetDebtPlanQuery(1500m, 500m))).Value;

        plan.TotalBalance.ShouldBe(15_000m);
        plan.TotalMinimums.ShouldBe(1270m);
        Scenario(plan.Base, DebtStrategyKind.Avalanche).TotalInterest.ShouldBe(4765.76m);
        Scenario(plan.Base, DebtStrategyKind.Avalanche).DebtFreeMonth.ShouldBe(new DateOnly(2027, 11, 1));
        Scenario(plan.Base, DebtStrategyKind.Snowball).TotalInterest.ShouldBe(4956.43m);
        Scenario(plan.Base, DebtStrategyKind.MinimumOnly).Months.ShouldBe(26);
        Scenario(plan.Base, DebtStrategyKind.Avalanche).Order.ShouldBe(["D1 Cartão", "D2 Cheque especial", "D3 Empréstimo", "D4 Consignado"]);
        plan.Base.LowestInterest.ShouldBe(DebtStrategyKind.Avalanche);
        Scenario(plan.WithExtra!, DebtStrategyKind.Avalanche).TotalInterest.ShouldBe(3005.58m);
        Scenario(plan.WithExtra!, DebtStrategyKind.Avalanche).Months.ShouldBe(10);
        plan.EngineVersion.ShouldBe(FinancialApp.Domain.Engines.Debt.DebtEngine.CurrentVersion.ToString());

        var defaults = (await QueryAsync(scope, new GetDebtPlanQuery())).Value;
        defaults.Base.MonthlyBudget.ShouldBe(1270m);
    }

    [Fact]
    public async Task Linked_recurrence_is_not_counted_twice()
    {
        await using var scope = Owner();
        var recurring = (await scope.HandleAsync<CreateRecurringCommand, Result<Guid>>(new CreateRecurringCommand(new RecurringFields(TransactionType.Expense, "Prestação do carro", 900m, false, _categories["expense.transporte.prestacao_do_veiculo"], _itau, null, RecurrenceFrequency.Monthly, 1, new DateOnly(2026, 10, 20))))).Value;

        await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("Financiamento", 1.5m, 900m, 20, DebtType.VehicleFinancing) with { LinkedRecurringTransactionId = recurring }, 30_000m));

        var flow = (await QueryAsync(scope, new GetCashFlowQuery(30))).Value;
        flow.Events.Count(e => e.Date == new DateOnly(2026, 10, 20) && e.Signed == -900m).ShouldBe(1);
        flow.Events.ShouldNotContain(e => e.Kind == CashFlowEventKind.LoanInstallment);
    }

    [Fact]
    public async Task Roles_and_tenant_isolation()
    {
        Guid id;
        await using (var owner = Owner())
        {
            id = await Loan(owner);
        }

        await using (var member = ActingAs.Scope(_factory, _member.Id, _family.Id))
        {
            (await member.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("X", 1m, 10m, 1), 100m))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await member.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(id, new DateOnly(2026, 10, 3), 10m))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await QueryAsync(member, new GetDebtsQuery())).Value.CanManage.ShouldBeFalse();
        }

        await using (var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id))
        {
            (await QueryAsync(viewer, new GetDebtPlanQuery())).IsSuccess.ShouldBeTrue("simular é permitido ao leitor");
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id);
        (await QueryAsync(foreign, new GetDebtsQuery())).Value.Active.ShouldBeEmpty();
        (await QueryAsync(foreign, new GetDebtQuery(id))).Error.ShouldBe(DebtErrors.NotFound);
        (await foreign.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(id, new DateOnly(2026, 10, 3), 10m))).Error.ShouldBe(DebtErrors.NotFound);
        (await foreign.HandleAsync<DeleteDebtCommand, Result>(new DeleteDebtCommand(id))).Error.ShouldBe(DebtErrors.NotFound);
        (await QueryAsync(foreign, new GetDebtPlanQuery())).Error.ShouldBe(DebtErrors.NoDebtsToPlan);
    }

    [Fact]
    public async Task Validation_and_future_dates()
    {
        await using var scope = Owner();
        var id = await Loan(scope);

        (await scope.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(id, new DateOnly(2026, 10, 4), 10m))).Error.ShouldBe(DebtErrors.FutureDate);
        (await scope.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(id, new DateOnly(2026, 10, 3), 827m, 500m, 280m))).Error.ShouldBe(DebtErrors.PaymentSplitMismatch);
        (await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("", 1m, 10m, 1), 100m))).Error.Type.ShouldBe(ErrorType.Validation);
        (await scope.HandleAsync<UpdateDebtBalanceCommand, Result>(new UpdateDebtBalanceCommand(id, 7000m))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetDebtQuery(id))).Value.History.Select(h => h.Source).ShouldBe([DebtBalanceSource.ManualUpdate, DebtBalanceSource.Creation]);
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private static DebtFields Fields(string creditor, decimal ratePercent, decimal installment, int dueDay, DebtType type = DebtType.PersonalLoan, AmortizationSystem system = AmortizationSystem.Price) =>
        new(creditor, type, ratePercent, RatePeriod.Monthly, system, installment, null, dueDay);

    private async Task<Guid> Loan(AsyncServiceScope scope) =>
        (await scope.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(Fields("Banco X", 3.5m, 827m, 15) with { TotalInstallments = 12, RemainingInstallments = 12 }, 8000m))).Value;

    private static DebtScenarioView Scenario(DebtComparisonView view, DebtStrategyKind kind) => view.Scenarios.Single(s => s.Strategy == kind);

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Engines.Recovery;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>docs/18 §6 e FIN-063, com valores calculados à mão.</summary>
public sealed class RecoveryPlanEngineTests
{
    private static readonly RecoveryPlanEngine Engine = new();
    private static readonly DateOnly Today = new(2027, 2, 10);

    private static HealthMonth Month(int month, decimal income, decimal expenses) => new(new DateOnly(2027, month, 1).AddMonths(-12), income, expenses, 0m, 0m);

    private static RecoveryInput Healthy(Func<RecoveryInput, RecoveryInput>? change = null)
    {
        var input = new RecoveryInput(
            Guid.NewGuid(), Today, "BRL",
            OverdueBills: 0, OverdueAmount: 0m, DeficitDate: null, DeficitBalance: null,
            ClosedMonths: [Month(11, 6000m, 4000m), Month(12, 6000m, 4000m), Month(1, 6000m, 4000m)],
            CurrentMonthInflows: 6000m, CurrentMonthOutflows: 4000m, DebtServiceMonthly: 0m,
            EssentialMonthly: 3000m, ReserveAccumulated: 20_000m, ReserveTargetMonths: 6,
            Debts: [], ExpensiveDebtsPayoffMonths: null, AllDebtsPayoffMonths: null,
            TopDiscretionary: [], DiscretionaryRecurring: [], NetWorthHistory: [10_000m, 12_000m], ActiveDebtPlan: null);
        return change is null ? input : change(input);
    }

    private static RecoveryStepResult Step(RecoveryPlanResult result, RecoveryStep step) => result.Steps.Single(s => s.Step == step);

    [Fact]
    public void Everything_done_has_no_current_step_and_no_recovery_mode()
    {
        var result = Engine.Calculate(Healthy()).Value;

        result.Steps.ShouldAllBe(s => s.Status == RecoveryStepStatus.Done);
        result.CurrentStep.ShouldBeNull();
        result.RecoveryMode.ShouldBeFalse();
    }

    [Fact]
    public void Fin063_deficit_of_400_with_expensive_debt_starts_at_eliminating_the_deficit()
    {
        var input = Healthy(i => i with
        {
            ClosedMonths = [Month(12, 5000m, 5400m), Month(1, 5000m, 5400m)],
            CurrentMonthInflows = 5000m,
            CurrentMonthOutflows = 5400m,
            ReserveAccumulated = 0m,
            Debts = [new RecoveryDebt("Cartão rotativo", 3000m, 3000m, 0.12m, true, false, false)],
            TopDiscretionary = [new RecoverySpending("Delivery", 640m), new RecoverySpending("Lazer", 300m)],
            DiscretionaryRecurring = [new RecoverySpending("Streaming", 55.90m)],
        });

        var result = Engine.Calculate(input).Value;

        result.CurrentStep.ShouldBe(RecoveryStep.EliminateDeficit);
        result.AverageMonthlyResult.ShouldBe(-400m);
        result.RecoveryMode.ShouldBeTrue();
        var step = Step(result, RecoveryStep.EliminateDeficit);
        step.Status.ShouldBe(RecoveryStepStatus.Current);
        step.Actions[0].ShouldBe("Delivery: R$ 640,00 por mês em média nos últimos 3 meses. Quanto disso dá para reduzir?");
        step.Actions.ShouldContain(a => a.Contains("Streaming (R$ 55,90)", StringComparison.Ordinal));
        Step(result, RecoveryStep.StabilizeCashFlow).Status.ShouldBe(RecoveryStepStatus.Done);
        Step(result, RecoveryStep.ExpensiveDebts).Status.ShouldBe(RecoveryStepStatus.Pending);
    }

    [Fact]
    public void Overdue_bills_put_stabilizing_first()
    {
        var result = Engine.Calculate(Healthy(i => i with { OverdueBills = 2, OverdueAmount = 450m, DeficitDate = new DateOnly(2027, 2, 20), DeficitBalance = -300m })).Value;

        result.CurrentStep.ShouldBe(RecoveryStep.StabilizeCashFlow);
        var step = Step(result, RecoveryStep.StabilizeCashFlow);
        step.Progress.ShouldBe(0.3333m, "1 de 3 critérios: nenhuma dívida em atraso");
        step.Actions[0].ShouldContain("2 contas vencidas (R$ 450,00)");
        step.Link.ShouldBe("fluxo-de-caixa");
        step.Actions[^1].ShouldStartWith("O saldo pode ficar negativo em 20/02");
        Engine.Calculate(Healthy(i => i with { DeficitDate = Today, DeficitBalance = -50m })).Value.Steps[0].Actions[0].ShouldStartWith("O saldo disponível já está negativo hoje");
    }

    [Fact]
    public void Minimum_reserve_estimate_uses_the_average_surplus()
    {
        var result = Engine.Calculate(Healthy(i => i with
        {
            ClosedMonths = [Month(12, 5000m, 4500m), Month(1, 5000m, 4500m)],
            ReserveAccumulated = 1000m,
        })).Value;

        result.CurrentStep.ShouldBe(RecoveryStep.MinimumReserve);
        var step = Step(result, RecoveryStep.MinimumReserve);
        step.Progress.ShouldBe(0.3333m, "1.000 de 3.000");
        step.EstimatedMonths.ShouldBe(4, "faltam 2.000; sobra média 500");
        Step(result, RecoveryStep.ExpensiveDebts).Status.ShouldBe(RecoveryStepStatus.Done, "sem dívidas, a etapa já está cumprida");
    }

    [Fact]
    public void Debt_progress_and_acceptable_financing()
    {
        var result = Engine.Calculate(Healthy(i => i with
        {
            Debts =
            [
                new RecoveryDebt("Cheque especial", 1000m, 4000m, 0.08m, true, false, false),
                new RecoveryDebt("Financiamento da casa", 200_000m, 250_000m, 0.008m, false, true, false),
            ],
            ExpensiveDebtsPayoffMonths = 3,
            ActiveDebtPlan = "Plano Avalanche",
        })).Value;

        result.CurrentStep.ShouldBe(RecoveryStep.ExpensiveDebts);
        var expensive = Step(result, RecoveryStep.ExpensiveDebts);
        expensive.Progress.ShouldBe(0.75m, "3.000 de 4.000 já pagos");
        expensive.EstimatedMonths.ShouldBe(3);
        expensive.Actions.ShouldContain(a => a.Contains("Plano Avalanche", StringComparison.Ordinal));
        Step(result, RecoveryStep.OtherDebts).Status.ShouldBe(RecoveryStepStatus.Pending, "o cheque especial ainda conta; o financiamento não");
    }

    [Fact]
    public void Heavy_installments_turn_on_recovery_mode_even_with_positive_flow()
    {
        Engine.Calculate(Healthy(i => i with { DebtServiceMonthly = 2000m })).Value.RecoveryMode.ShouldBeTrue("2.000 / 6.000 = 33% > 30%");
    }

    [Fact]
    public void Wealth_needs_savings_and_growth()
    {
        var result = Engine.Calculate(Healthy(i => i with { NetWorthHistory = [12_000m, 11_000m] })).Value;

        result.CurrentStep.ShouldBe(RecoveryStep.BuildWealth);
        Step(result, RecoveryStep.BuildWealth).Progress.ShouldBe(1m, "poupança de 33% já passa de 10%");
    }

    [Fact]
    public void Empty_workspace_concludes_nothing_and_asks_for_the_first_records()
    {
        // Espaço recém-criado: sem lançamentos nem dívidas, "nada vencido" e "nenhuma dívida" não provam nada.
        var result = Engine.Calculate(Healthy(i => i with
        {
            ClosedMonths = [],
            CurrentMonthInflows = 0m,
            CurrentMonthOutflows = 0m,
            EssentialMonthly = 0m,
            ReserveAccumulated = 0m,
            NetWorthHistory = [0m],
            HasFinancialData = false,
        })).Value;

        result.Steps.ShouldAllBe(s => s.Status != RecoveryStepStatus.Done && s.Progress == 0m);
        result.CurrentStep.ShouldBe(RecoveryStep.StabilizeCashFlow);
        result.RecoveryMode.ShouldBeFalse("sem dados não há o que alertar");
        Step(result, RecoveryStep.StabilizeCashFlow).Actions.ShouldHaveSingleItem().ShouldStartWith("Registre suas contas");
    }

    [Fact]
    public void Month_without_income_is_not_positive()
    {
        // Sem meses fechados e sem receita no mês: 0 ≥ 0 não mostra que a renda cobre as despesas (antes dava 50%).
        var result = Engine.Calculate(Healthy(i => i with { ClosedMonths = [], CurrentMonthInflows = 0m, CurrentMonthOutflows = 0m })).Value;

        var deficit = Step(result, RecoveryStep.EliminateDeficit);
        deficit.Status.ShouldNotBe(RecoveryStepStatus.Done);
        deficit.Progress.ShouldBe(0m);
    }
}

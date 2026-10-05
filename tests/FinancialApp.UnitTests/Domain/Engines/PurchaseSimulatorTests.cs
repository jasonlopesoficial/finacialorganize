using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Simulation;
using static FinancialApp.Domain.Engines.CashFlow.CashFlowDirection;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>docs/16 §6: notebook de 5.000,00 em 10x de 500,00 sobre o exemplo do §4.</summary>
public sealed class PurchaseSimulatorTests
{
    private static readonly DateOnly AsOf = new(2026, 11, 20);

    private static DateOnly D(int month, int day) => new(month >= 11 ? 2026 : 2027, month, day);

    private static CashFlowEvent Ev(DateOnly date, decimal amount, CashFlowDirection direction, CashFlowEventKind kind, string description, Certainty certainty = Certainty.Confirmed) =>
        new(date, amount, direction, kind, description, Guid.NewGuid(), certainty);

    private static CashFlowInput Base() => new(Guid.Empty, AsOf, "BRL", D(12, 31), 2150m,
    [
        Ev(D(11, 25), 120m, Outflow, CashFlowEventKind.RecurringBill, "Internet"),
        Ev(D(11, 30), 280m, Outflow, CashFlowEventKind.RecurringBill, "Energia", Certainty.Estimated),
        Ev(D(12, 5), 5000m, Inflow, CashFlowEventKind.Salary, "Salário", Certainty.Expected),
        Ev(D(12, 5), 1800m, Outflow, CashFlowEventKind.RecurringBill, "Aluguel"),
        Ev(D(12, 10), 2300m, Outflow, CashFlowEventKind.CardInvoice, "Fatura do cartão"),
        Ev(D(12, 15), 700m, Outflow, CashFlowEventKind.LoanInstallment, "Parcela do empréstimo"),
        Ev(D(12, 15), 1100m, Outflow, CashFlowEventKind.RecurringBill, "Escola"),
        Ev(D(12, 18), 1250m, Outflow, CashFlowEventKind.RecurringBill, "Seguro do carro"),
    ]);

    private static PurchaseScenario Card() => new("card", "10x no cartão", PurchasePaymentKind.CreditCard,
        [.. Enumerable.Range(0, 10).Select(i => new PurchasePayment(new DateOnly(2026, 12, 10).AddMonths(i), new DateOnly(2026, 12, 1).AddMonths(i), 500m))]);

    private static PurchaseScenario Later() => new("later", "À vista em fevereiro", PurchasePaymentKind.Cash,
        [new PurchasePayment(new DateOnly(2027, 2, 22), new DateOnly(2027, 2, 1), 5000m)]);

    private static PurchaseSimulationResult Run(params PurchaseScenario[] scenarios) =>
        new PurchaseSimulator().Calculate(new PurchaseSimulationInput(
            Guid.Empty, AsOf, "BRL", "Notebook", Base(), scenarios,
            AverageIncome: 5000m, MonthlyDebtService: 1100m, AverageSurplus: 1000m, PlannedCommitments: 800m,
            CategoryBudget: [new CategoryBudgetMonth(new DateOnly(2026, 12, 1), 300m, 0m)])).Value;

    [Fact]
    public void Notebook_in_10x_deepens_the_december_deficit_to_minus_900()
    {
        var result = Run(Card());

        result.BaseFirstDeficit!.Date.ShouldBe(D(12, 18));
        result.BaseFirstDeficit.Balance.ShouldBe(-400m);
        var card = result.Scenarios.ShouldHaveSingleItem();
        card.FirstDeficit!.Date.ShouldBe(D(12, 18));
        card.FirstDeficit.Balance.ShouldBe(-900m);
        card.CreatesOrDeepensDeficit.ShouldBeTrue();
        card.Notes.ShouldContain(n => n.Contains("−R$ 900,00", StringComparison.Ordinal) || n.Contains("-R$ 900,00", StringComparison.Ordinal));
    }

    [Fact]
    public void Commitment_goes_from_22_to_32_percent()
    {
        var card = Run(Card()).Scenarios[0];

        card.CommitmentBefore.ShouldBe(0.22m);
        card.CommitmentAfter.ShouldBe(0.32m, "(700 + 400 + 500) / 5.000");
        card.PaymentMonths.ShouldBe(10);
        card.LargestMonthlyPayment.ShouldBe(500m);
        card.TotalPaid.ShouldBe(5000m);
    }

    [Fact]
    public void Category_budget_of_300_reaches_167_percent()
    {
        var card = Run(Card()).Scenarios[0];

        card.WorstBudgetUsage.ShouldBe(1.6667m);
        card.WorstBudgetMonth.ShouldBe(new DateOnly(2026, 12, 1));
    }

    [Fact]
    public void Plans_delay_from_the_missing_surplus()
    {
        // Sobra 1.000, aportes 800; pagando 500 por 10 meses faltam 300 por mês = 3.000 ÷ 800 = 3,75 → 4 meses.
        Run(Card()).Scenarios[0].PlansDelayMonths.ShouldBe(4);
        PurchaseSimulator.PlansDelay(1000m, 0m, [500m]).ShouldBe(0, "sem aportes planejados não há atraso");
        PurchaseSimulator.PlansDelay(2000m, 800m, [500m]).ShouldBe(0, "a sobra ainda cobre os aportes");
    }

    [Fact]
    public void Buying_later_in_cash_does_not_touch_the_december_deficit()
    {
        var later = Run(Card(), Later()).Scenarios.Single(s => s.Key == "later");

        later.FirstDeficit!.Date.ShouldBe(D(12, 18));
        later.FirstDeficit.Balance.ShouldBe(-400m, "a compra fica fora de dezembro");
        later.CommitmentAfter.ShouldBe(0.22m, "à vista não cria parcela");
        later.WorstBudgetUsage.ShouldBeNull("sem orçamento em fevereiro");
    }
}

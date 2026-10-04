using FinancialApp.Domain.Engines.CashFlow;
using static FinancialApp.Domain.Engines.CashFlow.CashFlowDirection;

namespace FinancialApp.UnitTests.Domain.Engines;

public sealed class CashFlowOutlookTests
{
    [Fact]
    public void Baseline_averages_the_three_most_recent_closed_months()
    {
        VariableMonth[] history =
        [
            new(new DateOnly(2026, 8, 1), 9999m, 0m),
            new(new DateOnly(2026, 9, 1), 1000m, 0m),
            new(new DateOnly(2026, 10, 1), 1100m, 600m),
            new(new DateOnly(2026, 11, 1), 1201m, 0m),
        ];

        var baseline = CashFlowOutlook.Baseline(history);

        baseline.MonthsUsed.ShouldBe(3, "agosto fica de fora");
        baseline.Spending.ShouldBe(1100.33m, "(1000 + 1100 + 1201) / 3 = 1100,333…, arredondado ao materializar");
        baseline.Income.ShouldBe(200m);
    }

    [Fact]
    public void Baseline_without_history_is_none()
    {
        CashFlowOutlook.Baseline([]).ShouldBe(VariableBaseline.None);
    }

    [Fact]
    public void Estimate_splits_spending_in_four_with_cents_on_the_first_and_income_on_the_last_day()
    {
        var events = CashFlowOutlook.Estimate(new VariableBaseline(3, 1000.01m, 300m), new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28));

        var spending = events.Where(e => e.Kind == CashFlowEventKind.VariableSpending).ToList();
        spending.Select(e => e.Date.Day).ShouldBe([1, 8, 15, 22]);
        spending.Select(e => e.Amount).ShouldBe([250.01m, 250m, 250m, 250m]);
        spending.Sum(e => e.Amount).ShouldBe(1000.01m);
        spending.ShouldAllBe(e => e.Certainty == Certainty.Estimated);
        var income = events.Single(e => e.Kind == CashFlowEventKind.VariableIncome);
        income.Date.ShouldBe(new DateOnly(2027, 2, 28));
        income.Amount.ShouldBe(300m);
    }

    [Fact]
    public void Estimate_stops_at_the_horizon()
    {
        var events = CashFlowOutlook.Estimate(new VariableBaseline(1, 400m, 100m), new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 10));

        events.Select(e => e.Date.Day).ShouldBe([1, 8], "dias 15 e 22 e a receita do dia 28 ficam fora");
    }

    [Fact]
    public void Months_group_events_and_close_with_the_engine_balance()
    {
        var asOf = new DateOnly(2027, 1, 20);
        List<CashFlowEvent> events =
        [
            new(new DateOnly(2027, 1, 25), 300m, Outflow, CashFlowEventKind.RecurringBill, "Internet", null, Certainty.Expected),
            new(new DateOnly(2027, 2, 5), 5000m, Inflow, CashFlowEventKind.Salary, "Salário", null, Certainty.Expected),
            new(new DateOnly(2027, 2, 5), 1800m, Outflow, CashFlowEventKind.RecurringBill, "Aluguel", null, Certainty.Expected),
            new(new DateOnly(2027, 2, 10), 900m, Outflow, CashFlowEventKind.CardInvoice, "Fatura", null, Certainty.Confirmed),
            new(new DateOnly(2027, 2, 15), 700m, Outflow, CashFlowEventKind.LoanInstallment, "Empréstimo", null, Certainty.Expected),
        ];
        events.AddRange(CashFlowOutlook.Estimate(new VariableBaseline(3, 1200m, 0m), new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28)));
        var projection = new CashFlowEngine().Calculate(new CashFlowInput(Guid.Empty, asOf, "BRL", new DateOnly(2027, 2, 28), 1000m, events)).Value;

        var months = CashFlowOutlook.Months(projection);

        months.Count.ShouldBe(2);
        months[0].Bills.ShouldBe(300m);
        months[0].ClosingBalance.ShouldBe(700m);
        var february = months[1];
        february.Income.ShouldBe(5000m);
        february.Bills.ShouldBe(1800m);
        february.VariableSpending.ShouldBe(1200m);
        february.CardInvoices.ShouldBe(900m);
        february.Installments.ShouldBe(700m);
        february.Net.ShouldBe(400m);
        february.ClosingBalance.ShouldBe(1100m, "700 + 400");
        february.LowestBalance.ShouldBe(400m, "dia 1: 700 − 300 de gastos variáveis antes do salário");
    }

    [Fact]
    public void Explanation_labels_variable_spending()
    {
        var events = CashFlowOutlook.Estimate(new VariableBaseline(3, 800m, 0m), new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28));

        var steps = CashFlowEngine.Explain(1000m, events, new DateOnly(2027, 2, 28)).Steps;

        steps.Single(s => s.Code == "VARIABLE_SPENDING").Amount.ShouldBe(800m);
        steps[^1].Amount.ShouldBe(200m);
    }
}

using FinancialApp.Domain.Engines;
using FinancialApp.Domain.Engines.CashFlow;
using static FinancialApp.Domain.Engines.CashFlow.CashFlowDirection;

namespace FinancialApp.UnitTests.Domain.Engines;

public sealed class CashFlowEngineTests
{
    private static readonly CashFlowEngine Engine = new();
    private static readonly DateOnly AsOf = new(2026, 11, 20);

    private static DateOnly D(int month, int day) => new(month >= 11 ? 2026 : 2027, month, day);

    /// <summary>docs/16 §4.</summary>
    private static List<CashFlowEvent> DocumentExample() =>
    [
        Ev(D(11, 25), 120m, Outflow, CashFlowEventKind.RecurringBill, "Internet"),
        Ev(D(11, 30), 280m, Outflow, CashFlowEventKind.RecurringBill, "Energia", Certainty.Estimated),
        Ev(D(12, 5), 5000m, Inflow, CashFlowEventKind.Salary, "Salário", Certainty.Expected),
        Ev(D(12, 5), 1800m, Outflow, CashFlowEventKind.RecurringBill, "Aluguel"),
        Ev(D(12, 10), 2300m, Outflow, CashFlowEventKind.CardInvoice, "Fatura do cartão"),
        Ev(D(12, 15), 700m, Outflow, CashFlowEventKind.LoanInstallment, "Parcela do empréstimo"),
        Ev(D(12, 15), 1100m, Outflow, CashFlowEventKind.RecurringBill, "Escola"),
        Ev(D(12, 18), 1250m, Outflow, CashFlowEventKind.RecurringBill, "Seguro do carro"),
    ];

    [Fact]
    public void Document_example_deficit_on_december_18()
    {
        var result = Run(2150m, DocumentExample(), D(12, 31));

        var deficit = result.Value.Deficits.ShouldHaveSingleItem();
        deficit.StartDate.ShouldBe(D(12, 18));
        deficit.BalanceAtStart.ShouldBe(-400m);
        deficit.TriggerEvent.Description.ShouldBe("Seguro do carro");
        deficit.RecoveryDate.ShouldBeNull();
        result.Value.LowestBalance.ShouldBe(-400m);
        result.Value.ProjectedEndOfMonthBalance.ShouldBe(1750m, "fechamento de novembro");
        Balance(result, D(12, 10)).ShouldBe(2650m);
    }

    [Fact]
    public void Explanation_matches_the_document()
    {
        var steps = Run(2150m, DocumentExample(), D(12, 31)).Explanation.Steps;

        steps[0].Amount.ShouldBe(2150m);
        steps.Single(s => s.Code == "PROJECTED_INFLOWS").Amount.ShouldBe(5000m);
        steps.Single(s => s.Code == "PROJECTED_BILLS").Amount.ShouldBe(4550m);
        steps.Single(s => s.Code == "CARD_INVOICES").Amount.ShouldBe(2300m);
        steps.Single(s => s.Code == "INSTALLMENTS").Amount.ShouldBe(700m);
        steps[^1].ShouldBe(new ExplanationStep(steps.Count, "PROJECTED_BALANCE", "Saldo projetado em 18/12/2026", ExplanationOperator.Equals, -400m));
    }

    [Fact]
    public void Notebook_in_10x_deepens_the_deficit_to_minus_900()
    {
        var events = DocumentExample();
        events.Add(Ev(D(12, 10), 500m, Outflow, CashFlowEventKind.CardInvoice, "Fatura do cartão (notebook 1/10)"));

        Run(2150m, events, D(12, 31)).Value.Deficits.Single().BalanceAtStart.ShouldBe(-900m);
    }

    [Fact]
    public void Same_day_confirmed_inflows_come_before_outflows_and_estimated_inflows_last()
    {
        var events = new[]
        {
            Ev(D(11, 25), 1000m, Outflow, CashFlowEventKind.RecurringBill, "Aluguel"),
            Ev(D(11, 25), 800m, Inflow, CashFlowEventKind.OtherIncome, "Freela", Certainty.Estimated),
            Ev(D(11, 25), 500m, Inflow, CashFlowEventKind.Salary, "Salário", Certainty.Expected),
        };

        var result = Run(100m, events, D(11, 30));

        result.Value.OrderedEvents.Select(e => e.Description).ShouldBe(["Salário", "Aluguel", "Freela"]);
        result.Value.Deficits.ShouldBeEmpty("déficit é pelo saldo de fechamento do dia (docs/16 §3), que fecha em 400");
    }

    [Fact]
    public void Deficit_records_recovery_and_lowest_point()
    {
        var events = new[]
        {
            Ev(D(11, 22), 300m, Outflow, CashFlowEventKind.RecurringBill, "Conta"),
            Ev(D(11, 24), 100m, Outflow, CashFlowEventKind.RecurringBill, "Outra conta"),
            Ev(D(11, 28), 1000m, Inflow, CashFlowEventKind.Salary, "Salário", Certainty.Expected),
        };

        var deficit = Run(200m, events, D(11, 30)).Value.Deficits.Single();

        deficit.StartDate.ShouldBe(D(11, 22));
        deficit.LowestBalance.ShouldBe(-200m);
        deficit.LowestBalanceDate.ShouldBe(D(11, 24));
        deficit.RecoveryDate.ShouldBe(D(11, 28));
    }

    [Fact]
    public void Monthly_series_has_totals_and_lowest_daily_balance()
    {
        var december = Run(2150m, DocumentExample(), D(12, 31)).Value.Monthly.Single(m => m.Month == D(12, 1));

        december.Inflows.ShouldBe(5000m);
        december.Outflows.ShouldBe(7150m);
        december.LowestDailyBalance.ShouldBe(-400m);
        december.ClosingBalance.ShouldBe(-400m);
    }

    [Fact]
    public void Horizon_is_capped_at_400_days() =>
        Should.Throw<ArgumentOutOfRangeException>(() => Run(0m, [], AsOf.AddDays(401)));

    [Fact]
    public void Daily_series_is_complete_and_balances_add_up()
    {
        var result = Run(2150m, DocumentExample(), D(12, 31)).Value;

        result.Daily.Count.ShouldBe(42);
        result.Daily[^1].ClosingBalance.ShouldBe(2150m + DocumentExample().Sum(e => e.Signed));
    }

    private static CashFlowEvent Ev(DateOnly date, decimal amount, CashFlowDirection direction, CashFlowEventKind kind, string description, Certainty certainty = Certainty.Confirmed) =>
        new(date, amount, direction, kind, description, Guid.NewGuid(), certainty);

    private static EngineResult<CashFlowProjection> Run(decimal opening, IReadOnlyList<CashFlowEvent> events, DateOnly horizon) =>
        Engine.Calculate(new CashFlowInput(Guid.Empty, AsOf, "BRL", horizon, opening, events));

    private static decimal Balance(EngineResult<CashFlowProjection> result, DateOnly date) => result.Value.Daily.Single(d => d.Date == date).ClosingBalance;
}

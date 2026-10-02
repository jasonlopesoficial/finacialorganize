using FinancialApp.Domain.Engines.Installments;

namespace FinancialApp.UnitTests.Domain.Engines;

public sealed class InvoiceCycleCalculatorTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Theory]
    // FIN-038: fechamento 3, vencimento 10.
    [InlineData(3, 10, "2026-10-02", "2026-10-03", "2026-10-10")]
    [InlineData(3, 10, "2026-10-04", "2026-11-03", "2026-11-10")]
    [InlineData(3, 10, "2026-10-03", "2026-11-03", "2026-11-10")] // dia do fechamento → próxima
    // BR-BILL-006 (a): fechamento 31, vencimento 10.
    [InlineData(31, 10, "2026-04-29", "2026-04-30", "2026-05-10")]
    [InlineData(31, 10, "2026-04-30", "2026-05-31", "2026-06-10")]
    // BR-BILL-006 (b): fechamento 29, ano bissexto.
    [InlineData(29, 10, "2028-02-28", "2028-02-29", "2028-03-10")]
    [InlineData(29, 10, "2028-02-29", "2028-03-29", "2028-04-10")]
    // BR-BILL-006 (c): fechamento 30, ano não bissexto.
    [InlineData(30, 10, "2027-02-28", "2027-03-30", "2027-04-10")]
    // BR-BILL-005: fecha 28/10, vence 05/11.
    [InlineData(28, 5, "2026-10-15", "2026-10-28", "2026-11-05")]
    public void Purchase_lands_on_the_right_invoice(int closingDay, int dueDay, string purchase, string closing, string due)
    {
        var invoice = InvoiceCycleCalculator.InvoiceFor(DateOnly.Parse(purchase), new CardCycle(closingDay, dueDay));

        invoice.ClosingDate.ShouldBe(DateOnly.Parse(closing));
        invoice.DueDate.ShouldBe(DateOnly.Parse(due));
        invoice.ReferenceMonth.ShouldBe(new DateOnly(invoice.DueDate.Year, invoice.DueDate.Month, 1), "mês de referência = mês do vencimento");
    }

    [Fact]
    public void Period_is_inclusive_at_previous_closing_and_exclusive_at_current()
    {
        var invoice = InvoiceCycleCalculator.InvoiceFor(D(2026, 10, 15), new CardCycle(28, 5));

        invoice.PeriodStart.ShouldBe(D(2026, 9, 28));
        invoice.ClosingDate.ShouldBe(D(2026, 10, 28));
    }

    [Fact]
    public void Issuer_that_keeps_closing_day_purchase_in_current_invoice()
    {
        var cycle = new CardCycle(3, 10, ClosingDayPurchaseGoesToNextInvoice: false);

        InvoiceCycleCalculator.InvoiceFor(D(2026, 10, 3), cycle).DueDate.ShouldBe(D(2026, 10, 10));
        InvoiceCycleCalculator.InvoiceFor(D(2026, 10, 3), cycle).PeriodStart.ShouldBe(D(2026, 9, 4));
    }

    [Fact]
    public void Due_date_never_falls_on_or_before_closing()
    {
        // Fecha 28, vence 30: em fevereiro de 2027 o dia 30 não existe e cairia no próprio fechamento.
        var invoice = InvoiceCycleCalculator.InvoiceFor(D(2027, 2, 10), new CardCycle(28, 30));

        invoice.ClosingDate.ShouldBe(D(2027, 2, 28));
        invoice.DueDate.ShouldBe(D(2027, 3, 30));
    }
}

public sealed class InstallmentEngineTests
{
    private static readonly InstallmentEngine Engine = new();
    private static readonly Guid Workspace = Guid.CreateVersion7();

    [Fact]
    public void Fin039_notebook_in_10_on_card_closing_3_due_10()
    {
        var result = Engine.Calculate(Card(6000m, 10, new DateOnly(2026, 10, 15), new CardCycle(3, 10)));

        result.Value.Count.ShouldBe(10);
        result.Value.ShouldAllBe(l => l.Amount == 600m);
        result.Value[0].DueDate.ShouldBe(new DateOnly(2026, 11, 10));
        result.Value[^1].DueDate.ShouldBe(new DateOnly(2027, 8, 10));
        result.Value.Select(l => l.CompetenceDate).ShouldBe(result.Value.Select(l => l.Invoice!.ReferenceMonth), "competência = mês da fatura (BR-INST-005)");
        result.Version.ToString().ShouldBe("InstallmentEngine/1.0");
    }

    [Theory]
    [InlineData("100", 3, "33.34", "33.33")]
    [InlineData("1000", 3, "333.34", "333.33")]
    [InlineData("200", 3, "66.68", "66.66")]
    public void Cents_go_to_first_installment(string total, int count, string first, string others)
    {
        var lines = Engine.Calculate(Card(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), count, new DateOnly(2026, 10, 1), new CardCycle(3, 10))).Value;

        lines[0].Amount.ShouldBe(decimal.Parse(first, System.Globalization.CultureInfo.InvariantCulture));
        lines.Skip(1).ShouldAllBe(l => l.Amount == decimal.Parse(others, System.Globalization.CultureInfo.InvariantCulture));
        lines.Sum(l => l.Amount).ShouldBe(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Account_installments_keep_the_original_day_when_months_are_short()
    {
        var input = new InstallmentInput(Workspace, new DateOnly(2027, 1, 10), "BRL", 300m, 3, new DateOnly(2027, 1, 10), FirstDueDate: new DateOnly(2027, 1, 31));

        var lines = Engine.Calculate(input).Value;

        lines.Select(l => l.DueDate).ShouldBe([new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31)]);
        lines.ShouldAllBe(l => l.Invoice == null);
    }

    [Fact]
    public void Explanation_trace_shows_base_and_first_installment()
    {
        var steps = Engine.Calculate(Card(100m, 3, new DateOnly(2026, 10, 1), new CardCycle(3, 10))).Explanation.Steps;

        steps.Single(s => s.Code == "INSTALLMENT_BASE").Amount.ShouldBe(33.33m);
        steps.Single(s => s.Code == "INSTALLMENT_FIRST").Amount.ShouldBe(33.34m);
    }

    [Fact]
    public void Invalid_inputs_are_rejected()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Engine.Calculate(Card(100m, 0, new DateOnly(2026, 10, 1), new CardCycle(3, 10))));
        Should.Throw<ArgumentOutOfRangeException>(() => Engine.Calculate(Card(100m, 73, new DateOnly(2026, 10, 1), new CardCycle(3, 10))));
        Should.Throw<ArgumentException>(() => Engine.Calculate(Card(0.02m, 3, new DateOnly(2026, 10, 1), new CardCycle(3, 10))));
        Should.Throw<ArgumentException>(() => Engine.Calculate(new InstallmentInput(Workspace, new DateOnly(2026, 10, 1), "BRL", 100m, 2, new DateOnly(2026, 10, 1))));
    }

    [Fact]
    public void Same_input_gives_same_output() =>
        Engine.Calculate(Card(999.99m, 7, new DateOnly(2026, 1, 31), new CardCycle(31, 7))).Value
            .ShouldBe(Engine.Calculate(Card(999.99m, 7, new DateOnly(2026, 1, 31), new CardCycle(31, 7))).Value);

    private static InstallmentInput Card(decimal total, int count, DateOnly purchase, CardCycle cycle) =>
        new(Workspace, purchase, "BRL", total, count, purchase, Card: cycle);
}

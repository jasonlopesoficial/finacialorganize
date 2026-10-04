namespace FinancialApp.Domain.Engines.CashFlow;

/// <summary>Valores variáveis (sem recorrência nem parcelamento) de um mês fechado, por competência.</summary>
public sealed record VariableMonth(DateOnly Month, decimal Spending, decimal Income);

/// <param name="MonthsUsed">Meses fechados considerados (0 a <see cref="CashFlowOutlook.BaselineMonths"/>).</param>
/// <param name="Spending">Média mensal de gastos variáveis, em centavos.</param>
/// <param name="Income">Média mensal de receitas variáveis, em centavos.</param>
public sealed record VariableBaseline(int MonthsUsed, decimal Spending, decimal Income)
{
    public static readonly VariableBaseline None = new(0, 0m, 0m);
}

/// <summary>Um mês da projeção longa (FIN-067): receitas, contas, gastos variáveis, faturas, parcelas, resultado e saldo.</summary>
public sealed record MonthlyOutlook(
    DateOnly Month,
    decimal Income,
    decimal Bills,
    decimal VariableSpending,
    decimal CardInvoices,
    decimal Installments,
    decimal ClosingBalance,
    decimal LowestBalance)
{
    public decimal Outflows => Bills + VariableSpending + CardInvoices + Installments;

    public decimal Net => Income - Outflows;
}

/// <summary>
/// Projeção mês a mês para 6 ou 12 meses (T-205, FIN-067). Funções puras sobre o <see cref="CashFlowEngine"/>:
/// a premissa de valores variáveis (média dos últimos 3 meses fechados) vira eventos estimados explícitos, e o
/// resultado diário é agregado por mês em grupos que a pessoa reconhece.
/// </summary>
public static class CashFlowOutlook
{
    public const int BaselineMonths = 3;

    /// <summary>Média simples dos meses fechados mais recentes (até 3), arredondada a centavos ao materializar.</summary>
    public static VariableBaseline Baseline(IReadOnlyList<VariableMonth> closedMonths)
    {
        var used = closedMonths.OrderByDescending(m => m.Month).Take(BaselineMonths).ToList();
        if (used.Count == 0)
        {
            return VariableBaseline.None;
        }

        return new VariableBaseline(
            used.Count,
            Math.Round(used.Average(m => m.Spending), 2, MidpointRounding.AwayFromZero),
            Math.Round(used.Average(m => m.Income), 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// Eventos estimados a partir de <paramref name="firstMonth"/> até <paramref name="horizonEnd"/>. Gasto variável
    /// dividido em quatro partes (dias 1, 8, 15 e 22, centavos de diferença na primeira); receita variável no último dia
    /// do mês — premissa conservadora: o gasto chega antes da renda incerta.
    /// </summary>
    public static IReadOnlyList<CashFlowEvent> Estimate(VariableBaseline baseline, DateOnly firstMonth, DateOnly horizonEnd)
    {
        var events = new List<CashFlowEvent>();
        var quarter = Math.Round(baseline.Spending / 4m, 2, MidpointRounding.AwayFromZero);
        var first = baseline.Spending - (quarter * 3m);
        for (var month = new DateOnly(firstMonth.Year, firstMonth.Month, 1); month <= horizonEnd; month = month.AddMonths(1))
        {
            if (baseline.Spending > 0m)
            {
                foreach (var (day, amount) in new[] { (1, first), (8, quarter), (15, quarter), (22, quarter) })
                {
                    var date = month.AddDays(day - 1);
                    if (date <= horizonEnd && amount > 0m)
                    {
                        events.Add(new CashFlowEvent(date, amount, CashFlowDirection.Outflow, CashFlowEventKind.VariableSpending, "Gastos variáveis (média)", null, Certainty.Estimated));
                    }
                }
            }

            var last = month.AddMonths(1).AddDays(-1);
            if (baseline.Income > 0m && last <= horizonEnd)
            {
                events.Add(new CashFlowEvent(last, baseline.Income, CashFlowDirection.Inflow, CashFlowEventKind.VariableIncome, "Receitas variáveis (média)", null, Certainty.Estimated));
            }
        }

        return events;
    }

    /// <summary>Agrega a projeção por mês. O saldo de fechamento e o menor saldo vêm da série diária do motor.</summary>
    public static IReadOnlyList<MonthlyOutlook> Months(CashFlowProjection projection)
    {
        var byMonth = projection.OrderedEvents.ToLookup(e => new DateOnly(e.Date.Year, e.Date.Month, 1));
        return [.. projection.Monthly.Select(m =>
        {
            var events = byMonth[m.Month].ToList();
            decimal Out(Func<CashFlowEventKind, bool> kind) => events.Where(e => e.Direction == CashFlowDirection.Outflow && kind(e.Kind)).Sum(e => e.Amount);
            return new MonthlyOutlook(
                m.Month,
                events.Where(e => e.Direction == CashFlowDirection.Inflow).Sum(e => e.Amount),
                Out(k => k is not (CashFlowEventKind.VariableSpending or CashFlowEventKind.CardInvoice or CashFlowEventKind.LoanInstallment or CashFlowEventKind.DebtPayment)),
                Out(k => k == CashFlowEventKind.VariableSpending),
                Out(k => k == CashFlowEventKind.CardInvoice),
                Out(k => k is CashFlowEventKind.LoanInstallment or CashFlowEventKind.DebtPayment),
                m.ClosingBalance,
                m.LowestDailyBalance);
        })];
    }
}

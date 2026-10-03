namespace FinancialApp.Domain.Engines.Budget;

/// <summary>Item planejado do mês (categoria ou subcategoria de despesa).</summary>
public sealed record BudgetItemSnapshot(Guid ItemId, Guid CategoryId, decimal Planned);

/// <summary>Categoria de despesa para resolver a hierarquia (mãe → filhas).</summary>
public sealed record BudgetCategory(Guid Id, Guid? ParentId, string Name);

/// <summary>Realizado por categoria no mês (despesas por competência − estornos), com nº de lançamentos.</summary>
public sealed record CategorySpending(Guid CategoryId, decimal Amount, int Count);

/// <summary>Limiar já registrado para o item no mês (enviado ou suprimido): nunca dispara de novo.</summary>
public sealed record BudgetAlertRecord(Guid ItemId, int Threshold);

public sealed record BudgetInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    DateOnly Month,
    IReadOnlyList<BudgetItemSnapshot> Items,
    IReadOnlyList<BudgetCategory> Categories,
    IReadOnlyList<CategorySpending> Spending,
    IReadOnlyList<BudgetAlertRecord> AlertsAlreadySent) : EngineInput(WorkspaceId, AsOf, Currency);

public enum BudgetItemState
{
    OnTrack,
    Attention,
    Warning,
    Critical,
    Exceeded,
}

/// <param name="ItemId">Item do orçamento.</param>
/// <param name="CategoryId">Categoria do item.</param>
/// <param name="ParentItemId">Item da categoria-mãe, quando este é um sublimite (BR-BUD-004).</param>
/// <param name="Planned">Planejado.</param>
/// <param name="Actual">Realizado (inclui subcategorias quando o item é de categoria-mãe).</param>
/// <param name="Remaining">Planejado − realizado (negativo = estourado).</param>
/// <param name="UsedPercent">Realizado ÷ planejado × 100, em precisão total.</param>
/// <param name="State">Faixa pelo maior limiar atingido.</param>
/// <param name="TransactionCount">Lançamentos que compõem o realizado.</param>
public sealed record BudgetItemStatus(
    Guid ItemId,
    Guid CategoryId,
    Guid? ParentItemId,
    decimal Planned,
    decimal Actual,
    decimal Remaining,
    decimal UsedPercent,
    BudgetItemState State,
    int TransactionCount);

/// <param name="ItemId">Item que atingiu o limiar.</param>
/// <param name="Threshold">Maior limiar atingido ainda não registrado.</param>
/// <param name="Actual">Realizado no momento.</param>
/// <param name="Suppressed">Limiares menores pulados no mesmo salto: registrados para nunca dispararem depois.</param>
public sealed record BudgetAlertToSend(Guid ItemId, int Threshold, decimal Actual, IReadOnlyList<int> Suppressed);

public sealed record BudgetResult(
    IReadOnlyList<BudgetItemStatus> Items,
    decimal TotalPlanned,
    decimal TotalActual,
    decimal TotalRemaining,
    decimal? TotalUsedPercent,
    IReadOnlyList<CategorySpending> Unbudgeted,
    IReadOnlyList<BudgetAlertToSend> AlertsToSend);

/// <summary>
/// "Quanto já usei do orçamento?" (docs/17, BR-BUD-001..006). Puro: recebe itens, categorias, realizado por
/// categoria e alertas já registrados; devolve situação por item, totais sem dupla contagem, gastos fora do
/// orçamento e os alertas a enviar (só o maior limiar atingido num salto).
/// </summary>
public sealed class BudgetEngine : IFinancialEngine<BudgetInput, BudgetResult>
{
    public static readonly IReadOnlyList<int> Thresholds = [70, 80, 90, 100];

    public static readonly EngineVersion CurrentVersion = new("BudgetEngine", 1, 0);

    public EngineVersion Version => CurrentVersion;

    public EngineResult<BudgetResult> Calculate(BudgetInput input)
    {
        var parentOf = input.Categories.ToDictionary(c => c.Id, c => c.ParentId);
        var spending = input.Spending.GroupBy(s => s.CategoryId).ToDictionary(g => g.Key, g => (Amount: g.Sum(s => s.Amount), Count: g.Sum(s => s.Count)));
        var itemByCategory = input.Items.ToDictionary(i => i.CategoryId);

        var statuses = new List<BudgetItemStatus>();
        var warnings = new List<EngineWarning>();
        var steps = new List<ExplanationStep>();
        foreach (var item in input.Items)
        {
            // Item de categoria-mãe inclui todas as filhas; item de subcategoria só a própria (BR-BUD-002/004).
            var covered = input.Categories.Where(c => c.Id == item.CategoryId || c.ParentId == item.CategoryId).Select(c => c.Id).Append(item.CategoryId).ToHashSet();
            var actual = covered.Sum(id => spending.GetValueOrDefault(id).Amount);
            var count = covered.Sum(id => spending.GetValueOrDefault(id).Count);
            var percent = item.Planned > 0m ? actual / item.Planned * 100m : 0m;
            var parentItem = parentOf.GetValueOrDefault(item.CategoryId) is { } parent && itemByCategory.TryGetValue(parent, out var p) ? p.ItemId : (Guid?)null;
            statuses.Add(new BudgetItemStatus(item.ItemId, item.CategoryId, parentItem, item.Planned, actual, item.Planned - actual, percent, StateOf(percent), count));
            steps.Add(new ExplanationStep(steps.Count + 1, "BUDGET_ITEM", $"Planejado {item.Planned:0.00} − realizado {actual:0.00} ({count} lançamentos)", ExplanationOperator.Subtract, item.Planned - actual, item.ItemId.ToString()));
        }

        // Sublimites somando mais que a mãe: aviso, sem bloquear (BR-BUD-004).
        foreach (var parent in statuses.Where(s => s.ParentItemId is null))
        {
            var children = statuses.Where(s => s.ParentItemId == parent.ItemId).Sum(s => s.Planned);
            if (children > parent.Planned)
            {
                warnings.Add(new EngineWarning("SUBITEMS_EXCEED_PARENT", WarningSeverity.Attention, $"Os sublimites somam {children:0.00}, acima do limite da categoria ({parent.Planned:0.00})."));
            }
        }

        // Total: itens de nível mais alto (sublimites com mãe orçada não somam de novo, BR-BUD-005).
        var top = statuses.Where(s => s.ParentItemId is null).ToList();
        var totalPlanned = top.Sum(s => s.Planned);
        var totalActual = top.Sum(s => s.Actual);

        // Fora do orçamento: categoria sem item próprio nem item na mãe.
        var unbudgeted = spending
            .Where(kv => kv.Value.Amount != 0m && !itemByCategory.ContainsKey(kv.Key) && !(parentOf.GetValueOrDefault(kv.Key) is { } parent && itemByCategory.ContainsKey(parent)))
            .Select(kv => new CategorySpending(kv.Key, kv.Value.Amount, kv.Value.Count))
            .OrderByDescending(s => s.Amount)
            .ToList();

        var sent = input.AlertsAlreadySent.GroupBy(a => a.ItemId).ToDictionary(g => g.Key, g => g.Max(a => a.Threshold));
        var alerts = new List<BudgetAlertToSend>();
        foreach (var status in statuses)
        {
            var reached = Thresholds.Where(t => status.UsedPercent >= t).DefaultIfEmpty(0).Max();
            var already = sent.GetValueOrDefault(status.ItemId);
            if (reached > already)
            {
                var suppressed = Thresholds.Where(t => t > already && t < reached).ToList();
                alerts.Add(new BudgetAlertToSend(status.ItemId, reached, status.Actual, suppressed));
            }
        }

        var result = new BudgetResult(
            statuses,
            totalPlanned,
            totalActual,
            totalPlanned - totalActual,
            totalPlanned > 0m ? totalActual / totalPlanned * 100m : null,
            unbudgeted,
            alerts);
        return new EngineResult<BudgetResult>(result, CurrentVersion, new ExplanationTrace(steps), [], warnings);
    }

    public static BudgetItemState StateOf(decimal percent) => percent switch
    {
        >= 100m => BudgetItemState.Exceeded,
        >= 90m => BudgetItemState.Critical,
        >= 80m => BudgetItemState.Warning,
        >= 70m => BudgetItemState.Attention,
        _ => BudgetItemState.OnTrack,
    };

    /// <summary>
    /// Sugestão por categoria (docs/17 §5): mediana dos últimos 3 meses fechados (mês sem gasto = 0),
    /// arredondada para cima ao múltiplo de R$ 10. Só sugere com gasto em pelo menos 2 dos 3 meses.
    /// </summary>
    public static decimal? Suggest(IReadOnlyList<decimal> lastThreeMonths)
    {
        if (lastThreeMonths.Count != 3 || lastThreeMonths.Count(v => v > 0m) < 2)
        {
            return null;
        }

        var median = lastThreeMonths.Order().ElementAt(1);
        return Math.Ceiling(median / 10m) * 10m;
    }
}

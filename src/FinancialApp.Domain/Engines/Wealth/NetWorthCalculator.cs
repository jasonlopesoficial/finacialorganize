namespace FinancialApp.Domain.Engines.Wealth;

public enum NetWorthGroup
{
    Accounts,
    Investments,
    RealEstate,
    Vehicles,
    OtherAssets,
    Debts,
    CreditCards,
    NegativeAccounts,
    OtherLiabilities,
}

/// <summary>Uma linha do patrimônio: valor positivo; o lado (ativo ou passivo) vem do grupo.</summary>
public sealed record NetWorthItem(NetWorthGroup Group, string Name, decimal Value);

/// <param name="WorkspaceId">Workspace do cálculo.</param>
/// <param name="AsOf">Data de referência.</param>
/// <param name="Currency">Moeda.</param>
/// <param name="Accounts">Saldo atual de cada conta (BR-NW-001: todas, inclusive investimento e arquivadas com saldo).</param>
/// <param name="ManualAssets">Bens registrados à mão, já no grupo certo.</param>
/// <param name="Debts">Saldo devedor das dívidas ativas.</param>
/// <param name="CardsUsed">Limite utilizado de cada cartão (BR-CARD-003).</param>
/// <param name="ManualLiabilities">Passivos registrados à mão.</param>
public sealed record NetWorthInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<(string Name, decimal Balance)> Accounts,
    IReadOnlyList<NetWorthItem> ManualAssets,
    IReadOnlyList<(string Name, decimal Balance)> Debts,
    IReadOnlyList<(string Name, decimal Used)> CardsUsed,
    IReadOnlyList<(string Name, decimal Balance)> ManualLiabilities) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record NetWorthResult(decimal Assets, decimal Liabilities, decimal NetWorth, IReadOnlyList<NetWorthItem> Items);

/// <summary>
/// Patrimônio líquido (docs/06 BR-NW-001..003): ativos − passivos. Conta com saldo negativo vira passivo (nunca ativo
/// negativo); itens zerados ficam de fora. Puro e determinístico.
/// </summary>
public sealed class NetWorthCalculator : IFinancialEngine<NetWorthInput, NetWorthResult>
{
    public static readonly EngineVersion CurrentVersion = new("NetWorthCalculator", 1, 0);

    public EngineVersion Version => CurrentVersion;

    public static bool IsAsset(NetWorthGroup group) => group <= NetWorthGroup.OtherAssets;

    public EngineResult<NetWorthResult> Calculate(NetWorthInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var items = new List<NetWorthItem>();
        foreach (var (name, balance) in input.Accounts)
        {
            if (balance > 0m)
            {
                items.Add(new NetWorthItem(NetWorthGroup.Accounts, name, balance));
            }
            else if (balance < 0m)
            {
                items.Add(new NetWorthItem(NetWorthGroup.NegativeAccounts, name, -balance));
            }
        }

        items.AddRange(input.ManualAssets.Where(a => a.Value > 0m && IsAsset(a.Group)));
        items.AddRange(input.Debts.Where(d => d.Balance > 0m).Select(d => new NetWorthItem(NetWorthGroup.Debts, d.Name, d.Balance)));
        items.AddRange(input.CardsUsed.Where(c => c.Used > 0m).Select(c => new NetWorthItem(NetWorthGroup.CreditCards, c.Name, c.Used)));
        items.AddRange(input.ManualLiabilities.Where(l => l.Balance > 0m).Select(l => new NetWorthItem(NetWorthGroup.OtherLiabilities, l.Name, l.Balance)));

        var assets = items.Where(i => IsAsset(i.Group)).Sum(i => i.Value);
        var liabilities = items.Where(i => !IsAsset(i.Group)).Sum(i => i.Value);
        var trace = new ExplanationTrace(
        [
            new ExplanationStep(1, "ASSETS", "Ativos: contas e bens", ExplanationOperator.Start, assets),
            new ExplanationStep(2, "LIABILITIES", "Passivos: dívidas, cartões e saldos negativos", ExplanationOperator.Subtract, liabilities),
            new ExplanationStep(3, "NET_WORTH", "Patrimônio líquido", ExplanationOperator.Equals, assets - liabilities),
        ]);
        var assumptions = new List<Assumption>
        {
            new("MANUAL_VALUES", "Bens e passivos registrados à mão valem pela última avaliação informada, sem cotação automática."),
            new("CARD_USED", "Cartões entram pelo limite utilizado: faturas em aberto e parcelas futuras já lançadas."),
        };
        var warnings = new List<EngineWarning>();
        if (input.Debts.Count > 0 && input.CardsUsed.Any(c => c.Used > 0m))
        {
            warnings.Add(new EngineWarning("POSSIBLE_DOUBLE_COUNT", WarningSeverity.Info, "Se uma dívida cadastrada já representa compras parceladas no cartão, o valor aparece duas vezes. Nesse caso, ajuste a dívida."));
        }

        if (input.Debts.Count > 0 && items.Any(i => i.Group == NetWorthGroup.NegativeAccounts))
        {
            warnings.Add(new EngineWarning("POSSIBLE_OVERDRAFT_DOUBLE_COUNT", WarningSeverity.Info, "Se uma dívida de cheque especial cadastrada é o mesmo saldo negativo de uma conta, o valor aparece duas vezes. Nesse caso, mantenha só um dos dois."));
        }

        return new EngineResult<NetWorthResult>(new NetWorthResult(assets, liabilities, assets - liabilities, items), Version, trace, assumptions, warnings);
    }
}

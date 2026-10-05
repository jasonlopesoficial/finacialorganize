namespace FinancialApp.Domain.Engines.Family;

public sealed record FamilyMember(Guid MemberId, string Name);

public sealed record MemberShare(Guid MemberId, decimal Amount);

/// <summary>Despesa rateada: quem pagou e a parte de cada membro (a soma das partes é o valor da despesa).</summary>
public sealed record SharedExpense(Guid TransactionId, DateOnly Date, string Description, Guid PayerMemberId, IReadOnlyList<MemberShare> Shares);

/// <summary>Acerto registrado: <c>From</c> pagou <c>Amount</c> a <c>To</c> fora do sistema.</summary>
public sealed record SettlementFact(Guid FromMemberId, Guid ToMemberId, decimal Amount);

public sealed record FamilyBalanceInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<FamilyMember> Members,
    IReadOnlyList<SharedExpense> Expenses,
    IReadOnlyList<SettlementFact> Settlements) : EngineInput(WorkspaceId, AsOf, Currency);

/// <summary>
/// Saldo de um membro. <c>PaidForOthers</c>: partes dos outros em despesas que ele pagou. <c>OwnSharesPaidByOthers</c>:
/// partes dele em despesas pagas por outros. <c>Net</c> positivo = tem a receber; negativo = deve.
/// </summary>
public sealed record MemberBalance(
    Guid MemberId,
    string Name,
    decimal PaidForOthers,
    decimal OwnSharesPaidByOthers,
    decimal SettlementsPaid,
    decimal SettlementsReceived,
    decimal Net);

/// <summary>Acerto sugerido: <c>From</c> paga <c>Amount</c> a <c>To</c>.</summary>
public sealed record SuggestedTransfer(Guid FromMemberId, string FromName, Guid ToMemberId, string ToName, decimal Amount);

public sealed record FamilyBalanceResult(IReadOnlyList<MemberBalance> Balances, IReadOnlyList<SuggestedTransfer> Transfers)
{
    public bool IsSettled => Transfers.Count == 0;
}

/// <summary>
/// Rateio com acerto (T-303). Cada despesa rateada credita a quem pagou as partes dos outros e debita de cada um a
/// própria parte; um acerto registrado reduz a dívida de quem pagou. Os acertos sugeridos casam o maior devedor com o
/// maior credor até zerar, o que dá no máximo (membros − 1) transferências. Valores em centavos exatos, sem
/// arredondamento: as partes já chegam com 2 casas. Puro e determinístico.
/// </summary>
public sealed class FamilyBalanceEngine : IFinancialEngine<FamilyBalanceInput, FamilyBalanceResult>
{
    public static readonly EngineVersion CurrentVersion = new("FamilyBalanceEngine", 1, 0);

    public EngineVersion Version => CurrentVersion;

    public EngineResult<FamilyBalanceResult> Calculate(FamilyBalanceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var names = input.Members.ToDictionary(m => m.MemberId, m => m.Name);
        var paidForOthers = new Dictionary<Guid, decimal>();
        var ownByOthers = new Dictionary<Guid, decimal>();
        var settlementsPaid = new Dictionary<Guid, decimal>();
        var settlementsReceived = new Dictionary<Guid, decimal>();
        var steps = new List<ExplanationStep>();
        static void Add(Dictionary<Guid, decimal> map, Guid key, decimal value) => map[key] = map.GetValueOrDefault(key) + value;

        foreach (var expense in input.Expenses.OrderBy(e => e.Date).ThenBy(e => e.TransactionId))
        {
            foreach (var share in expense.Shares.Where(s => s.MemberId != expense.PayerMemberId))
            {
                Add(paidForOthers, expense.PayerMemberId, share.Amount);
                Add(ownByOthers, share.MemberId, share.Amount);
                steps.Add(new ExplanationStep(
                    steps.Count + 1, "SHARE", $"{Name(names, share.MemberId)} deve a {Name(names, expense.PayerMemberId)} a parte de {expense.Description}",
                    ExplanationOperator.Add, share.Amount, expense.TransactionId.ToString()));
            }
        }

        foreach (var settlement in input.Settlements)
        {
            Add(settlementsPaid, settlement.FromMemberId, settlement.Amount);
            Add(settlementsReceived, settlement.ToMemberId, settlement.Amount);
            steps.Add(new ExplanationStep(
                steps.Count + 1, "SETTLEMENT", $"{Name(names, settlement.FromMemberId)} acertou com {Name(names, settlement.ToMemberId)}",
                ExplanationOperator.Subtract, settlement.Amount));
        }

        var ids = input.Members.Select(m => m.MemberId)
            .Concat(paidForOthers.Keys).Concat(ownByOthers.Keys).Concat(settlementsPaid.Keys).Concat(settlementsReceived.Keys)
            .Distinct()
            .ToList();
        var balances = ids.Select(id =>
            {
                var paid = paidForOthers.GetValueOrDefault(id);
                var own = ownByOthers.GetValueOrDefault(id);
                var sent = settlementsPaid.GetValueOrDefault(id);
                var received = settlementsReceived.GetValueOrDefault(id);
                return new MemberBalance(id, Name(names, id), paid, own, sent, received, paid - own + sent - received);
            })
            .OrderByDescending(b => b.Net)
            .ThenBy(b => b.Name, StringComparer.Ordinal)
            .ToList();

        var transfers = Suggest(balances);
        var trace = new ExplanationTrace([.. steps, .. balances.Select((b, i) => new ExplanationStep(steps.Count + i + 1, "NET", $"Saldo de {b.Name}", ExplanationOperator.Equals, b.Net, b.MemberId.ToString()))]);
        return new EngineResult<FamilyBalanceResult>(
            new FamilyBalanceResult(balances, transfers),
            Version,
            trace,
            [new Assumption("PAYER_IS_RESPONSIBLE", "Quem pagou a despesa é o responsável pelo lançamento."), new Assumption("SETTLEMENTS_OUTSIDE", "Acertos são pagamentos feitos entre vocês fora do sistema; não entram como receita nem despesa.")],
            []);
    }

    /// <summary>Maior devedor paga ao maior credor, repetidamente; empates pelo nome, para ser determinístico.</summary>
    private static List<SuggestedTransfer> Suggest(IReadOnlyList<MemberBalance> balances)
    {
        var creditors = balances.Where(b => b.Net > 0m).Select(b => (b.MemberId, b.Name, Left: b.Net)).ToList();
        var debtors = balances.Where(b => b.Net < 0m).Select(b => (b.MemberId, b.Name, Left: -b.Net)).ToList();
        var transfers = new List<SuggestedTransfer>();
        while (creditors.Count > 0 && debtors.Count > 0)
        {
            var creditor = creditors.OrderByDescending(c => c.Left).ThenBy(c => c.Name, StringComparer.Ordinal).First();
            var debtor = debtors.OrderByDescending(d => d.Left).ThenBy(d => d.Name, StringComparer.Ordinal).First();
            var amount = Math.Min(creditor.Left, debtor.Left);
            transfers.Add(new SuggestedTransfer(debtor.MemberId, debtor.Name, creditor.MemberId, creditor.Name, amount));
            creditors.Remove(creditor);
            debtors.Remove(debtor);
            if (creditor.Left > amount)
            {
                creditors.Add(creditor with { Left = creditor.Left - amount });
            }

            if (debtor.Left > amount)
            {
                debtors.Add(debtor with { Left = debtor.Left - amount });
            }
        }

        return transfers;
    }

    private static string Name(IReadOnlyDictionary<Guid, string> names, Guid id) => names.GetValueOrDefault(id) ?? "Ex-membro";
}

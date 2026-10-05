using FinancialApp.Domain.Engines.Family;
using FinancialApp.Domain.Family;
using FinancialApp.Domain.Transactions;

namespace FinancialApp.UnitTests.Domain.Family;

/// <summary>T-303: rateio no lançamento, acerto e saldo entre membros, com valores calculados à mão.</summary>
public sealed class FamilySharingTests
{
    private static readonly Guid Workspace = Guid.NewGuid();
    private static readonly Guid Jason = Guid.NewGuid();
    private static readonly Guid Ana = Guid.NewGuid();
    private static readonly Guid Bia = Guid.NewGuid();
    private static readonly Guid Caio = Guid.NewGuid();
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static readonly FamilyBalanceEngine Engine = new();

    private static Transaction Rent(Guid? payer = null, decimal amount = 1800m, TransactionType type = TransactionType.Expense) =>
        Transaction.CreateEntry(Workspace, type, "Aluguel", amount, Day, null, TransactionStatus.Paid, Guid.NewGuid(), Guid.NewGuid(), payer, null).Value;

    private static FamilyBalanceResult Balance(IReadOnlyList<SharedExpense> expenses, IReadOnlyList<SettlementFact>? settlements = null) =>
        Engine.Calculate(new FamilyBalanceInput(
            Workspace, Day, "BRL",
            [new(Jason, "Jason"), new(Ana, "Ana"), new(Bia, "Bia"), new(Caio, "Caio")],
            expenses,
            settlements ?? [])).Value;

    private static SharedExpense Expense(Guid payer, params (Guid Member, decimal Amount)[] shares) =>
        new(Guid.NewGuid(), Day, "Despesa", payer, [.. shares.Select(s => new MemberShare(s.Member, s.Amount))]);

    [Fact]
    public void Rent_of_1800_paid_by_jason_half_each_means_ana_owes_900()
    {
        var rent = Rent(Jason);
        rent.SetShares([(Jason, 900m), (Ana, 900m)]).IsSuccess.ShouldBeTrue();

        var result = Balance([new SharedExpense(rent.Id, Day, "Aluguel", Jason, [.. rent.Shares.Select(s => new MemberShare(s.MemberId, s.Amount))])]);

        result.Balances.Single(b => b.MemberId == Jason).Net.ShouldBe(900m);
        result.Balances.Single(b => b.MemberId == Ana).Net.ShouldBe(-900m);
        result.Transfers.ShouldHaveSingleItem().ShouldBe(new SuggestedTransfer(Ana, "Ana", Jason, "Jason", 900m));
    }

    [Fact]
    public void Shares_must_close_with_the_total_and_need_a_payer()
    {
        Rent(Jason).SetShares([(Jason, 900m), (Ana, 800m)]).Error.Message
            .ShouldBe("As partes somam R$ 1.700,00, mas o lançamento é de R$ 1.800,00: diferença de R$ 100,00.");
        Rent(payer: null).SetShares([(Jason, 900m), (Ana, 900m)]).Error.ShouldBe(TransactionErrors.SharePayerRequired);
        Rent(Jason).SetShares([(Jason, 1800m)]).Error.ShouldBe(TransactionErrors.InvalidShareParts);
        Rent(Jason).SetShares([(Ana, 900m), (Ana, 900m)]).Error.ShouldBe(TransactionErrors.InvalidShareParts);
        Rent(Jason).SetShares([(Jason, 900.005m), (Ana, 899.995m)]).Error.ShouldBe(TransactionErrors.InvalidAmount);
        Rent(Jason, type: TransactionType.Income).SetShares([(Jason, 900m), (Ana, 900m)]).Error.ShouldBe(TransactionErrors.ShareNotAllowed);
    }

    [Fact]
    public void Changing_the_amount_or_removing_the_payer_undoes_the_shares()
    {
        var rent = Rent(Jason);
        rent.SetShares([(Jason, 900m), (Ana, 900m)]);
        rent.UpdateEntry("Aluguel", 1800m, Day, null, rent.AccountId!.Value, rent.CategoryId!.Value, Ana, null).IsSuccess.ShouldBeTrue();
        rent.Shares.Count.ShouldBe(2, "trocar quem pagou mantém as partes");

        rent.UpdateEntry("Aluguel", 2000m, Day, null, rent.AccountId!.Value, rent.CategoryId!.Value, Ana, null);
        rent.Shares.ShouldBeEmpty("o valor mudou: as partes não fecham mais");

        rent.SetShares([(Jason, 1000m), (Ana, 1000m)]).IsSuccess.ShouldBeTrue();
        rent.UpdateEntry("Aluguel", 2000m, Day, null, rent.AccountId!.Value, rent.CategoryId!.Value, null, null);
        rent.Shares.ShouldBeEmpty("sem quem pagou não há rateio");
    }

    [Fact]
    public void Three_people_with_a_settlement()
    {
        // Mercado 300 pago por Jason (100 cada); luz 150 paga por Ana (50 cada); Bia já pagou 50 a Jason.
        // Jason: +200 − 50 − 50 recebidos = +100. Ana: +100 − 100 = 0. Bia: −100 − 50 + 50 pagos = −100.
        var result = Balance(
            [Expense(Jason, (Jason, 100m), (Ana, 100m), (Bia, 100m)), Expense(Ana, (Jason, 50m), (Ana, 50m), (Bia, 50m))],
            [new SettlementFact(Bia, Jason, 50m)]);

        result.Balances.Single(b => b.MemberId == Jason).ShouldBe(new MemberBalance(Jason, "Jason", 200m, 50m, 0m, 50m, 100m));
        result.Balances.Single(b => b.MemberId == Ana).Net.ShouldBe(0m);
        result.Balances.Single(b => b.MemberId == Bia).ShouldBe(new MemberBalance(Bia, "Bia", 0m, 150m, 50m, 0m, -100m));
        result.Transfers.ShouldBe([new SuggestedTransfer(Bia, "Bia", Jason, "Jason", 100m)]);
    }

    [Fact]
    public void Suggestions_match_largest_debtor_with_largest_creditor()
    {
        // Saldos: Jason +70, Ana +30, Bia −60, Caio −40 → Bia paga 60 a Jason, Caio 30 a Ana e 10 a Jason.
        var result = Balance([Expense(Jason, (Bia, 60m), (Caio, 10m)), Expense(Ana, (Caio, 30m))]);

        result.Transfers.ShouldBe(
        [
            new SuggestedTransfer(Bia, "Bia", Jason, "Jason", 60m),
            new SuggestedTransfer(Caio, "Caio", Ana, "Ana", 30m),
            new SuggestedTransfer(Caio, "Caio", Jason, "Jason", 10m),
        ]);
        result.Balances.Sum(b => b.Net).ShouldBe(0m);
    }

    [Fact]
    public void Settled_family_and_former_members()
    {
        Balance([Expense(Jason, (Ana, 100m))], [new SettlementFact(Ana, Jason, 100m)]).IsSettled.ShouldBeTrue();

        var former = Guid.NewGuid();
        Balance([Expense(Jason, (former, 40m), (Ana, 60m))]).Transfers.ShouldContain(t => t.FromName == "Ex-membro" && t.Amount == 40m);
    }

    [Fact]
    public void Settlement_rules()
    {
        MemberSettlement.Record(Workspace, Ana, Ana, 10m, Day, null, Day).Error.ShouldBe(FamilyErrors.SameMember);
        MemberSettlement.Record(Workspace, Ana, Jason, 0m, Day, null, Day).Error.ShouldBe(FamilyErrors.InvalidAmount);
        MemberSettlement.Record(Workspace, Ana, Jason, 10m, Day.AddDays(1), null, Day).Error.ShouldBe(FamilyErrors.FutureDate);
        MemberSettlement.Record(Workspace, Ana, Jason, 10m, Day, "  Pix  ", Day).Value.Notes.ShouldBe("Pix");
    }
}

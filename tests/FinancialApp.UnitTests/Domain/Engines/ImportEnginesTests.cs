using FinancialApp.Domain.Engines.Categorization;
using FinancialApp.Domain.Engines.Imports;

namespace FinancialApp.UnitTests.Domain.Engines;

public sealed class ImportEnginesTests
{
    private static readonly Guid Food = Guid.CreateVersion7();
    private static readonly Guid Transport = Guid.CreateVersion7();
    private static readonly Guid Other = Guid.CreateVersion7();

    [Theory]
    [InlineData("IFOOD *RESTAURANTE 1234 SAO PAULO", "IFOOD RESTAURANTE")]
    [InlineData("Compra Cartão Débito - Padaria São José 12/10", "PADARIA SAO JOSE")]
    [InlineData("UBER *TRIP HELP.UBER.COM", "UBER TRIP HELP UBER COM")]
    [InlineData("PAG*JoseDaSilva", "JOSEDASILVA")]
    [InlineData("MP *LOJAXYZ", "LOJAXYZ")]
    [InlineData("MAGAZINE LUIZA PARC 03/10", "MAGAZINE LUIZA")]
    [InlineData("DROGASIL 0234 CURITIBA PR", "DROGASIL")]
    [InlineData("PIX ENVIADO Maria", "PIX ENVIADO MARIA")]
    [InlineData("  ", "")]
    public void Normalizes_statement_descriptions(string raw, string expected)
    {
        MerchantNormalizer.Normalize(raw).ShouldBe(expected);
    }

    [Fact]
    public void Rules_win_then_history_then_dictionary()
    {
        CategorizationRuleInput[] rules = [new(Guid.CreateVersion7(), RuleMatchType.Contains, "PADARIA SAO JOSE", Food, true, "criada por você")];
        CategorizedHistory[] history = [new("UBER TRIP", Transport, true), new("UBER TRIP", Transport, true), new("UBER TRIP", Other, true)];
        DictionaryEntry[] dictionary = [new("UBER", Transport, true), new("IFOOD", Food, true)];

        var byRule = CategorizationEngine.Suggest("PADARIA SAO JOSE", true, rules, history, dictionary);
        byRule.Source.ShouldBe(CategorySuggestionSource.Rule);
        byRule.CategoryId.ShouldBe(Food);
        byRule.Confidence.ShouldBe(1m);

        var lowConsistency = CategorizationEngine.Suggest("UBER TRIP", true, rules, history, dictionary);
        lowConsistency.Source.ShouldBe(CategorySuggestionSource.Dictionary, "2 de 3 (67%) não chega a 80%");
        lowConsistency.Confidence.ShouldBe(0.70m);

        var consistent = CategorizationEngine.Suggest("UBER TRIP", true, rules, [.. history.Take(2)], dictionary);
        consistent.Source.ShouldBe(CategorySuggestionSource.History);
        consistent.Confidence.ShouldBe(0.95m);
        consistent.Reason.ShouldBe("2 de 2 lançamentos anteriores.");

        CategorizationEngine.Suggest("LOJA QUALQUER", true, rules, history, dictionary).Source.ShouldBe(CategorySuggestionSource.None);
        CategorizationEngine.Suggest("IFOOD RESTAURANTE", false, rules, history, dictionary).Source.ShouldBe(CategorySuggestionSource.None, "receita não usa regras de despesa");
    }

    [Fact]
    public void Equals_rule_beats_contains_rule()
    {
        var specific = Guid.CreateVersion7();
        CategorizationRuleInput[] rules =
        [
            new(Guid.CreateVersion7(), RuleMatchType.Contains, "POSTO", Other, true, "x"),
            new(specific, RuleMatchType.Equals, "POSTO IPIRANGA", Transport, true, "x"),
        ];

        CategorizationEngine.Suggest("POSTO IPIRANGA", true, rules, [], []).RuleId.ShouldBe(specific);
        CategorizationEngine.Matches("SUPERPOSTO", RuleMatchType.Contains, "POSTO").ShouldBeTrue();
        CategorizationEngine.Matches("UBERABA", RuleMatchType.Contains, "UBE").ShouldBeFalse("padrão curto só casa palavra inteira");
    }

    [Fact]
    public void Duplicates_by_fitid_and_by_heuristic_within_two_days()
    {
        var id = Guid.CreateVersion7();
        ExistingEntry[] existing = [new(id, new DateOnly(2026, 10, 1), -45.90m, "PADARIA SAO JOSE", "FIT123")];

        DuplicateDetector.Find(new DateOnly(2026, 9, 1), -1m, "OUTRO", "FIT123", existing).Kind.ShouldBe(DuplicateKind.SameExternalId);
        DuplicateDetector.Find(new DateOnly(2026, 10, 3), -45.90m, "PADARIA SAO JOSE LTDA", null, existing).ShouldBe(new DuplicateMatch(DuplicateKind.Probable, id));
        DuplicateDetector.Find(new DateOnly(2026, 10, 4), -45.90m, "PADARIA SAO JOSE", null, existing).Kind.ShouldBe(DuplicateKind.None, "3 dias");
        DuplicateDetector.Find(new DateOnly(2026, 10, 1), 45.90m, "PADARIA SAO JOSE", null, existing).Kind.ShouldBe(DuplicateKind.None, "sinal oposto");
        DuplicateDetector.Find(new DateOnly(2026, 10, 1), -45.90m, "MERCADO", null, existing).Kind.ShouldBe(DuplicateKind.None, "outro comerciante");
    }
}

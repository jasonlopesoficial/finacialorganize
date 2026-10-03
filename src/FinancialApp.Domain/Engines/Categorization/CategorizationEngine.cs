namespace FinancialApp.Domain.Engines.Categorization;

public enum RuleMatchType
{
    Equals,
    StartsWith,
    Contains,
}

public enum CategorySuggestionSource
{
    None,
    Rule,
    History,
    Dictionary,
}

/// <summary>Regra do workspace sobre o comerciante normalizado (sem regex: BR-IMP-009).</summary>
public sealed record CategorizationRuleInput(Guid RuleId, RuleMatchType MatchType, string Pattern, Guid CategoryId, bool IsExpense, string Origin);

/// <summary>Lançamento anterior do workspace (últimos 12 meses): comerciante normalizado e categoria.</summary>
public sealed record CategorizedHistory(string Merchant, Guid CategoryId, bool IsExpense);

/// <summary>Entrada do dicionário curado já resolvida para a categoria do workspace.</summary>
public sealed record DictionaryEntry(string Pattern, Guid CategoryId, bool IsExpense);

public sealed record CategorySuggestion(Guid? CategoryId, CategorySuggestionSource Source, decimal Confidence, string Reason, Guid? RuleId = null);

/// <summary>
/// Sugestão de categoria (docs/18 §8.2, BR-IMP-007): regras do usuário (igualdade antes de início antes de "contém")
/// → histórico do workspace (≥ 2 ocorrências e ≥ 80% de consistência) → dicionário curado (o padrão que aparece
/// primeiro no texto vence: "IFOOD RESTAURANTE" é delivery) → sem categoria.
/// Nunca usa dados de outros workspaces. Função pura.
/// </summary>
public static class CategorizationEngine
{
    public static readonly EngineVersion Version = new("CategorizationEngine", 1, 0);

    public const decimal AutoApplyConfidence = 0.90m;

    public static CategorySuggestion Suggest(
        string merchant,
        bool isExpense,
        IReadOnlyCollection<CategorizationRuleInput> rules,
        IReadOnlyCollection<CategorizedHistory> history,
        IReadOnlyCollection<DictionaryEntry> dictionary)
    {
        if (string.IsNullOrWhiteSpace(merchant))
        {
            return new CategorySuggestion(null, CategorySuggestionSource.None, 0m, "Descrição vazia.");
        }

        var rule = rules
            .Where(r => r.IsExpense == isExpense && Matches(merchant, r.MatchType, r.Pattern))
            .OrderBy(r => r.MatchType)
            .ThenByDescending(r => r.Pattern.Length)
            .ThenBy(r => r.RuleId)
            .FirstOrDefault();
        if (rule is not null)
        {
            return new CategorySuggestion(rule.CategoryId, CategorySuggestionSource.Rule, 1m, $"Regra: {Describe(rule.MatchType)} \"{rule.Pattern}\" ({rule.Origin}).", rule.RuleId);
        }

        var same = history.Where(h => h.IsExpense == isExpense && h.Merchant == merchant).ToList();
        if (same.Count >= 2)
        {
            var top = same.GroupBy(h => h.CategoryId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
            var share = (decimal)top.Count() / same.Count;
            if (share >= 0.8m)
            {
                var confidence = Math.Round(0.80m + (0.15m * (share - 0.8m) / 0.2m), 2);
                return new CategorySuggestion(top.Key, CategorySuggestionSource.History, confidence, $"{top.Count()} de {same.Count} lançamentos anteriores.");
            }
        }

        var entry = dictionary
            .Where(d => d.IsExpense == isExpense && Matches(merchant, RuleMatchType.Contains, d.Pattern))
            .OrderBy(d => merchant.IndexOf(d.Pattern, StringComparison.Ordinal))
            .ThenByDescending(d => d.Pattern.Length)
            .FirstOrDefault();
        return entry is null
            ? new CategorySuggestion(null, CategorySuggestionSource.None, 0m, "Sem regra nem histórico para este comerciante.")
            : new CategorySuggestion(entry.CategoryId, CategorySuggestionSource.Dictionary, 0.70m, $"Comerciante conhecido ({entry.Pattern}).");
    }

    public static bool Matches(string merchant, RuleMatchType type, string pattern) => type switch
    {
        RuleMatchType.Equals => merchant == pattern,
        RuleMatchType.StartsWith => merchant.StartsWith(pattern, StringComparison.Ordinal),
        _ => (" " + merchant + " ").Contains(" " + pattern + " ", StringComparison.Ordinal) || merchant.Contains(pattern, StringComparison.Ordinal) && pattern.Length >= 4,
    };

    private static string Describe(RuleMatchType type) => type switch
    {
        RuleMatchType.Equals => "igual a",
        RuleMatchType.StartsWith => "começa com",
        _ => "contém",
    };
}

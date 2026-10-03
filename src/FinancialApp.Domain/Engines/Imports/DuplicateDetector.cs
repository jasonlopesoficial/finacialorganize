namespace FinancialApp.Domain.Engines.Imports;

public enum DuplicateKind
{
    None,
    SameExternalId,
    Probable,
}

/// <summary>Lançamento existente na mesma conta (valor com sinal) para comparação.</summary>
public sealed record ExistingEntry(Guid TransactionId, DateOnly Date, decimal SignedAmount, string Merchant, string? ExternalId);

public sealed record DuplicateMatch(DuplicateKind Kind, Guid? TransactionId);

/// <summary>
/// Duplicados de importação (BR-IMP-004, FIN-099): mesmo identificador do banco (FITID) é duplicado certo; mesma
/// conta, mesmo valor, data a até 2 dias e comerciante semelhante é provável. A heurística nunca descarta: só marca.
/// </summary>
public static class DuplicateDetector
{
    public const int DateToleranceDays = 2;

    public static DuplicateMatch Find(DateOnly date, decimal signedAmount, string merchant, string? externalId, IEnumerable<ExistingEntry> existing)
    {
        var candidates = existing as IReadOnlyCollection<ExistingEntry> ?? [.. existing];
        if (!string.IsNullOrWhiteSpace(externalId) && candidates.FirstOrDefault(e => e.ExternalId == externalId) is { } strong)
        {
            return new DuplicateMatch(DuplicateKind.SameExternalId, strong.TransactionId);
        }

        var probable = candidates
            .Where(e => e.SignedAmount == signedAmount && Math.Abs(e.Date.DayNumber - date.DayNumber) <= DateToleranceDays && Similar(e.Merchant, merchant))
            .OrderBy(e => Math.Abs(e.Date.DayNumber - date.DayNumber))
            .FirstOrDefault();
        return probable is null ? new DuplicateMatch(DuplicateKind.None, null) : new DuplicateMatch(DuplicateKind.Probable, probable.TransactionId);
    }

    /// <summary>Iguais, um contido no outro, ou ao menos metade das palavras em comum (Jaccard ≥ 0,5).</summary>
    public static bool Similar(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return a.Length == b.Length;
        }

        if (a == b || a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))
        {
            return true;
        }

        var left = a.Split(' ').ToHashSet();
        var right = b.Split(' ').ToHashSet();
        var common = left.Intersect(right).Count();
        return common > 0 && (decimal)common / left.Union(right).Count() >= 0.5m;
    }
}

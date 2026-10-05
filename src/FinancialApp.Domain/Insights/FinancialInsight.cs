using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Insights;

namespace FinancialApp.Domain.Insights;

public enum InsightStatus
{
    New,
    Seen,
    Dismissed,
    Expired,
}

/// <summary>
/// Insight gerado (docs/09 <c>intelligence.financial_insights</c>): texto já com os números calculados, parâmetros e
/// detalhes como evidência, e a versão do motor. Um por chave <c>código|assunto|período</c>; dispensar com
/// <see cref="SuppressSubject"/> impede novos insights da mesma regra para o mesmo assunto.
/// </summary>
public sealed class FinancialInsight : Entity, IWorkspaceOwned
{
    public const int CodeMaxLength = 60;
    public const int SubjectMaxLength = 120;
    public const int DedupMaxLength = 200;

    private FinancialInsight()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Subject { get; private set; } = string.Empty;

    public string Period { get; private set; } = string.Empty;

    public string DedupKey { get; private set; } = string.Empty;

    public InsightSeverity Severity { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Message { get; private set; } = string.Empty;

    public string? Link { get; private set; }

    public string Parameters { get; private set; } = "{}";

    public List<string> Details { get; private set; } = [];

    public InsightStatus Status { get; private set; }

    public bool SuppressSubject { get; private set; }

    public DateTimeOffset GeneratedAt { get; private set; }

    public DateOnly ValidUntil { get; private set; }

    public string EngineVersion { get; private set; } = string.Empty;

    public static string KeyOf(string code, string subject, string period) => Truncate($"{code}|{subject}|{period}", DedupMaxLength);

    public static FinancialInsight Create(Guid workspaceId, InsightResult result, string parameters, string engineVersion, DateOnly validUntil, DateTimeOffset now) => new()
    {
        WorkspaceId = Guard.NotEmpty(workspaceId),
        Code = Truncate(result.Code, CodeMaxLength),
        Subject = Truncate(result.Subject, SubjectMaxLength),
        Period = result.Period,
        DedupKey = KeyOf(result.Code, result.Subject, result.Period),
        Severity = result.Severity,
        Title = result.Title,
        Message = result.Message,
        Link = result.Link,
        Parameters = parameters,
        Details = [.. result.Details],
        Status = InsightStatus.New,
        GeneratedAt = now,
        ValidUntil = validUntil,
        EngineVersion = engineVersion,
    };

    public bool IsActive(DateOnly today) => Status is InsightStatus.New or InsightStatus.Seen && ValidUntil >= today;

    public void MarkSeen()
    {
        if (Status == InsightStatus.New)
        {
            Status = InsightStatus.Seen;
        }
    }

    /// <summary>Dispensar; com <paramref name="forSubject"/>, a regra não volta para este assunto ("não mostrar novamente").</summary>
    public void Dismiss(bool forSubject)
    {
        Status = InsightStatus.Dismissed;
        SuppressSubject = forSubject;
    }

    public void Expire()
    {
        if (Status is InsightStatus.New or InsightStatus.Seen)
        {
            Status = InsightStatus.Expired;
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

public static class InsightErrors
{
    public static readonly Error NotFound = Error.NotFound("Insight.NotFound", "Insight não encontrado.");
}

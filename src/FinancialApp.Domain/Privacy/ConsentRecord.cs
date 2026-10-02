using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Privacy;

public enum LegalDocumentType
{
    TermsOfUse = 1,
    PrivacyPolicy = 2,
}

/// <summary>
/// Aceite de um documento legal numa versão específica (FIN-091, docs/12-lgpd.md). Imutável: nova versão exige
/// novo registro. Pertence ao usuário (não ao workspace). IP e navegador servem de evidência do aceite.
/// </summary>
public sealed class ConsentRecord : Entity
{
    public const int VersionMaxLength = 20;

    private ConsentRecord()
    {
    }

    public Guid UserId { get; private set; }

    public LegalDocumentType DocumentType { get; private set; }

    public string DocumentVersion { get; private set; } = string.Empty;

    public DateTimeOffset AcceptedAt { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public static ConsentRecord Accept(
        Guid userId,
        LegalDocumentType documentType,
        string documentVersion,
        DateTimeOffset acceptedAt,
        string? ipAddress,
        string? userAgent)
    {
        Guard.NotEmpty(userId);
        Guard.NotNullOrWhiteSpace(documentVersion);
        if (documentVersion.Length > VersionMaxLength)
        {
            throw new ArgumentException("Versão do documento muito longa.", nameof(documentVersion));
        }

        return new ConsentRecord
        {
            UserId = userId,
            DocumentType = documentType,
            DocumentVersion = documentVersion,
            AcceptedAt = acceptedAt,
            IpAddress = ipAddress,
            UserAgent = userAgent,
        };
    }
}

using FinancialApp.Domain.Privacy;

namespace FinancialApp.Application.Privacy;

/// <summary>
/// Versões vigentes dos documentos legais. Publicar nova versão = alterar a configuração; usuários precisam aceitar
/// de novo no próximo acesso (FIN-091). Textos: NEEDS LEGAL VALIDATION.
/// </summary>
public sealed class LegalDocumentsOptions
{
    public const string SectionName = "Legal";

    public string TermsOfUseVersion { get; set; } = "2026-10-01";

    public string PrivacyPolicyVersion { get; set; } = "2026-10-01";

    public string CurrentVersionOf(LegalDocumentType type) => type switch
    {
        LegalDocumentType.TermsOfUse => TermsOfUseVersion,
        LegalDocumentType.PrivacyPolicy => PrivacyPolicyVersion,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static readonly IReadOnlyList<LegalDocumentType> Required = [LegalDocumentType.TermsOfUse, LegalDocumentType.PrivacyPolicy];
}

namespace FinancialApp.Web.Identity;

/// <summary>
/// URL pública da aplicação usada nos links enviados por e-mail. Nunca derivar do cabeçalho Host da requisição:
/// um Host forjado geraria links legítimos apontando para o domínio do atacante (envenenamento de link de reset).
/// Obrigatória fora de Development/Testing.
/// </summary>
public sealed class AppUrlOptions
{
    public const string SectionName = "App";

    public string? PublicBaseUrl { get; set; }
}

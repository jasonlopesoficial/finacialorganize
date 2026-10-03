namespace FinancialApp.Application.Common.Abstractions;

/// <summary>Recursos que podem ser ligados por ambiente ou por workspace (FIN-089). Nome estável = chave no banco.</summary>
public static class FeatureFlagNames
{
    public const string OpenFinance = "OpenFinance";
    public const string AI = "AI";
    public const string DebtPlannerV2 = "DebtPlannerV2";
    public const string FamilySharing = "FamilySharing";
    public const string InvestmentModule = "InvestmentModule";

    public static readonly IReadOnlyList<(string Name, string Description)> All =
    [
        (OpenFinance, "Conexão com bancos pelo Open Finance"),
        (AI, "Assistente que explica os números (a IA nunca calcula)"),
        (DebtPlannerV2, "Plano de dívidas salvo, estratégia personalizada e acompanhamento"),
        (FamilySharing, "Recursos extras de compartilhamento familiar"),
        (InvestmentModule, "Módulo de investimentos e patrimônio"),
    ];
}

/// <summary>Consulta se um recurso está ligado para o workspace atual (ou para todos).</summary>
public interface IFeatureFlags
{
    Task<bool> IsEnabledAsync(string flag, CancellationToken cancellationToken);
}

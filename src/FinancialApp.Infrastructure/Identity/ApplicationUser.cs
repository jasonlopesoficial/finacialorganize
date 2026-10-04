using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Infrastructure.Identity;

/// <summary>
/// Usuário de login (ASP.NET Core Identity). Não possui dados financeiros: eles pertencem ao Workspace (ADR-006).
/// Id Guid v7 gerado na aplicação.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public const int FullNameMaxLength = 120;

    public ApplicationUser() => Id = Guid.CreateVersion7();

    [PersonalData]
    public string FullName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Último workspace usado: o login leva direto a ele (FIN-003). Revalidado contra a associação a cada uso.</summary>
    public Guid? LastWorkspaceId { get; set; }

    /// <summary>Pedido de exclusão (FIN-093): acesso bloqueado na hora; dados eliminados após a carência.</summary>
    public DateTimeOffset? DeletionRequestedAt { get; set; }

    public const int ThemePreferenceMaxLength = 10;

    /// <summary>Tema escolhido ("dark" ou "light"); nulo usa o padrão (escuro). Vale em todos os aparelhos da pessoa.</summary>
    public string? ThemePreference { get; set; }

    /// <summary>Quando os dados pessoais foram anonimizados e os financeiros eliminados.</summary>
    public DateTimeOffset? PurgedAt { get; set; }
}

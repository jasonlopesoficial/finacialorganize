using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Billing;

namespace FinancialApp.Web.Components.Admin;

/// <summary>Rótulos pt-BR da área administrativa.</summary>
public static class AdminTexts
{
    public static string Of(SubscriptionStatus? status) => status switch
    {
        SubscriptionStatus.Trialing => "Em teste",
        SubscriptionStatus.Active => "Ativa",
        SubscriptionStatus.PastDue => "Em atraso",
        SubscriptionStatus.Suspended => "Suspensa",
        SubscriptionStatus.Canceled => "Cancelada",
        SubscriptionStatus.Expired => "Expirada",
        _ => "—",
    };

    public static string Of(WorkspaceStatus status) => status switch
    {
        WorkspaceStatus.Active => "Ativo",
        WorkspaceStatus.ReadOnly => "Somente leitura",
        WorkspaceStatus.PendingDeletion => "Exclusão agendada",
        _ => "Excluído",
    };

    public static string Of(WorkspaceRole role) => role switch
    {
        WorkspaceRole.Owner => "Dono(a)",
        WorkspaceRole.Admin => "Administrador(a)",
        WorkspaceRole.Member => "Membro",
        _ => "Leitor(a)",
    };

    public static string Of(MemberStatus status) => status == MemberStatus.Active ? "Ativo" : "Removido";

    public static string Of(PaymentEventProcessing status) => status switch
    {
        PaymentEventProcessing.Pending => "Na fila",
        PaymentEventProcessing.Processed => "Processado",
        PaymentEventProcessing.Ignored => "Ignorado",
        _ => "Com falha",
    };
}

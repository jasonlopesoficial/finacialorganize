using FinancialApp.Application.Workspaces;
using FinancialApp.Web.Email;
using FinancialApp.Web.Identity;

namespace FinancialApp.Web.Tenancy;

/// <summary>Envia o convite com link montado a partir da URL pública (nunca do cabeçalho Host).</summary>
public sealed class InvitationNotifier(AccountEmails emails, AccountLinks links) : IInvitationNotifier
{
    public Task SendAsync(string email, string workspaceName, string inviterName, string rawToken, CancellationToken cancellationToken) =>
        emails.SendInvitationAsync(
            email,
            workspaceName,
            inviterName,
            links.WithQuery("convite", new Dictionary<string, object?> { ["token"] = rawToken }),
            cancellationToken);
}

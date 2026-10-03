using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Web.Email;
using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Web.Identity;

public enum LoginStatus
{
    Succeeded,
    RequiresTwoFactor,
    LockedOut,
    EmailNotConfirmed,
    Invalid,

    /// <summary>Senha certa, mas a conta está em exclusão (FIN-093): acesso encerrado.</summary>
    PendingDeletion,
}

/// <summary>
/// Login por senha (FIN-003): bloqueio após 5 falhas, mensagem genérica, auditoria e alerta de bloqueio por e-mail.
/// Não revela existência de conta: e-mail desconhecido gasta o mesmo trabalho de hash e "não confirmado" só é
/// informado quando a senha está correta.
/// </summary>
public sealed class LoginService(
    SignInManager<ApplicationUser> signIn,
    UserManager<ApplicationUser> users,
    IPasswordHasher<ApplicationUser> hasher,
    IAuditService audit,
    AccountEmails emails)
{
    // Hash fixo para equalizar o tempo de resposta quando o e-mail não existe.
    private static readonly Lazy<string> DummyHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString()));

    public async Task<LoginStatus> PasswordSignInAsync(string email, string password, bool rememberMe, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            hasher.VerifyHashedPassword(new ApplicationUser(), DummyHash.Value, password);
            await AuditAsync(AuditActions.LoginFailed, null, "invalid-credentials", ct);
            return LoginStatus.Invalid;
        }

        if (user.DeletionRequestedAt is not null)
        {
            // Só revela o estado a quem sabe a senha.
            var valid = await users.CheckPasswordAsync(user, password);
            await AuditAsync(AuditActions.LoginFailed, user.Id, valid ? "pending-deletion" : "invalid-credentials", ct);
            return valid ? LoginStatus.PendingDeletion : LoginStatus.Invalid;
        }

        var wasLockedOut = await users.IsLockedOutAsync(user);
        var result = await signIn.PasswordSignInAsync(user, password, rememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            await AuditAsync(AuditActions.LoginSucceeded, user.Id, null, ct);
            return LoginStatus.Succeeded;
        }

        if (result.RequiresTwoFactor)
        {
            // Login só se completa (e é auditado) após o segundo fator.
            return LoginStatus.RequiresTwoFactor;
        }

        if (result.IsLockedOut)
        {
            if (wasLockedOut)
            {
                await AuditAsync(AuditActions.LoginFailed, user.Id, "locked-out", ct);
            }
            else
            {
                await AuditAsync(AuditActions.LockedOut, user.Id, null, ct);
                await emails.SendLockoutAlertAsync(user.Email!, ct);
            }

            return LoginStatus.LockedOut;
        }

        if (result.IsNotAllowed)
        {
            // O Identity recusa contas não confirmadas antes de checar a senha; só revelamos o motivo com senha certa.
            if (await users.CheckPasswordAsync(user, password))
            {
                await AuditAsync(AuditActions.LoginFailed, user.Id, "email-not-confirmed", ct);
                return LoginStatus.EmailNotConfirmed;
            }

            await users.AccessFailedAsync(user);
        }

        await AuditAsync(AuditActions.LoginFailed, user.Id, "invalid-credentials", ct);
        return LoginStatus.Invalid;
    }

    private Task AuditAsync(string action, Guid? userId, string? reason, CancellationToken ct) =>
        audit.RecordAsync(
            new AuditEntry(
                action,
                "User",
                userId,
                reason is null ? null : new Dictionary<string, string> { ["reason"] = reason },
                Succeeded: action == AuditActions.LoginSucceeded,
                ActorUserId: userId),
            ct);
}

using System.Text;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Privacy;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.Web.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace FinancialApp.Web.Identity;

public sealed record RegistrationRequest(string FullName, string Email, string Password);

/// <summary>Links absolutos usados nos e-mails do cadastro (montados pela página, que conhece a URL base).</summary>
public sealed record RegistrationLinks(Func<Guid, string, string> ConfirmEmail, string Login, string ForgotPassword);

public enum RegistrationStatus
{
    /// <summary>Conta criada ou e-mail já existente: a UI responde igual nos dois casos (FIN-001).</summary>
    Accepted,

    /// <summary>Dados recusados pelas políticas (ex.: senha fraca); <see cref="RegistrationOutcome.Errors"/> traz o motivo.</summary>
    Rejected,
}

public sealed record RegistrationOutcome(RegistrationStatus Status, IReadOnlyList<string> Errors)
{
    public static readonly RegistrationOutcome Accepted = new(RegistrationStatus.Accepted, []);

    public static RegistrationOutcome Rejected(IEnumerable<string> errors) => new(RegistrationStatus.Rejected, errors.ToList());
}

/// <summary>
/// Cadastro (FIN-001, FIN-091): usuário e aceite dos documentos legais na mesma transação; e-mail existente recebe
/// resposta neutra e aviso ao titular; auditoria após o commit.
/// </summary>
public sealed class RegistrationService(
    UserManager<ApplicationUser> users,
    AppDbContext db,
    ICommandHandler<AcceptLegalDocumentsCommand, Result> acceptLegalDocuments,
    AccountEmails emails,
    IAuditService audit,
    TimeProvider clock)
{
    private static readonly HashSet<string> DuplicateCodes =
        [nameof(IdentityErrorDescriber.DuplicateEmail), nameof(IdentityErrorDescriber.DuplicateUserName)];

    public async Task<RegistrationOutcome> RegisterAsync(RegistrationRequest request, RegistrationLinks links, CancellationToken ct)
    {
        var email = request.Email.Trim();
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
        {
            await HandleExistingAsync(existing, links, ct);
            return RegistrationOutcome.Accepted;
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = request.FullName.Trim(),
            CreatedAt = clock.GetUtcNow(),
        };

        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var created = await users.CreateAsync(user, request.Password);
            if (!created.Succeeded)
            {
                await transaction.RollbackAsync(ct);
                if (created.Errors.Any(e => DuplicateCodes.Contains(e.Code)))
                {
                    // Corrida entre duas requisições com o mesmo e-mail: mesma resposta neutra.
                    return RegistrationOutcome.Accepted;
                }

                return RegistrationOutcome.Rejected(created.Errors.Select(e => e.Description));
            }

            var consent = await acceptLegalDocuments.Handle(
                new AcceptLegalDocumentsCommand(user.Id, LegalDocumentsOptions.Required), ct);
            if (consent.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return RegistrationOutcome.Rejected([consent.Error.Message]);
            }

            await transaction.CommitAsync(ct);
        }

        await audit.RecordAsync(new AuditEntry(AuditActions.UserRegistered, "User", user.Id, ActorUserId: user.Id), ct);
        await SendConfirmationAsync(user, links, ct);
        return RegistrationOutcome.Accepted;
    }

    public async Task SendConfirmationAsync(ApplicationUser user, RegistrationLinks links, CancellationToken ct)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        await emails.SendConfirmationLinkAsync(user.Email!, links.ConfirmEmail(user.Id, code), ct);
    }

    private async Task HandleExistingAsync(ApplicationUser existing, RegistrationLinks links, CancellationToken ct)
    {
        await audit.RecordAsync(
            new AuditEntry(AuditActions.RegistrationAttemptForExistingEmail, "User", existing.Id, Succeeded: false, ActorUserId: existing.Id),
            ct);

        if (!await users.IsEmailConfirmedAsync(existing))
        {
            // Conta criada e nunca confirmada: o mais útil é reenviar a confirmação.
            await SendConfirmationAsync(existing, links, ct);
            return;
        }

        await emails.SendExistingAccountNoticeAsync(existing.Email!, links.Login, links.ForgotPassword, ct);
    }
}

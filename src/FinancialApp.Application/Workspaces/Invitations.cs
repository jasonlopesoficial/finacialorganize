using System.Security.Cryptography;
using System.Text;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Application.Workspaces;

/// <summary>Token de convite: 256 bits aleatórios (CSPRNG) em base64url; no banco só o SHA-256 (BR-INV-002).</summary>
public static class InvitationTokens
{
    public static (string Raw, byte[] Hash) Generate()
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (raw, Hash(raw));
    }

    public static byte[] Hash(string raw) => SHA256.HashData(Encoding.ASCII.GetBytes(raw));
}

// ---------- Enviar ----------

[RequiresPermission(Permission.MembersManage)]
public sealed record SendInvitationCommand(string Email, WorkspaceRole Role, MemberRelationship Relationship) : ICommand<Result<Guid>>;

public sealed class SendInvitationValidator : AbstractValidator<SendInvitationCommand>
{
    public SendInvitationValidator()
    {
        RuleFor(x => x.Email).NotEmpty().WithMessage("Informe o e-mail.").EmailAddress().WithMessage("Informe um e-mail válido.").MaximumLength(254);
        RuleFor(x => x.Role).IsInEnum().NotEqual(WorkspaceRole.Owner).WithMessage("Escolha Administrador, Membro ou Visualizador.");
        RuleFor(x => x.Relationship).IsInEnum();
    }
}

/// <summary>FIN-009, BR-INV-001/006/007, BR-MEM-002.</summary>
public sealed class SendInvitationHandler(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    CurrentMembership membership,
    IWorkspaceDirectory directory,
    IInvitationNotifier notifier,
    IAuditService audit,
    TimeProvider clock) : ICommandHandler<SendInvitationCommand, Result<Guid>>
{
    public const int DailyLimit = 20;
    public static readonly Error DailyLimitReached = Error.Conflict("Invitation.DailyLimit", $"Limite de {DailyLimit} convites por dia atingido. Tente amanhã.");

    public async Task<Result<Guid>> Handle(SendInvitationCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (command.Role == WorkspaceRole.Admin && membership.Role != WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OnlyOwnerManagesAdmins;
        }

        var workspace = await db.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == tenant.WorkspaceId, cancellationToken);
        var email = Invitation.NormalizeEmail(command.Email);
        var invitations = db.Set<Invitation>();

        // Expira convites vencidos antes de contar vagas (BR-INV-003).
        foreach (var due in await invitations.Where(i => i.Status == InvitationStatus.Pending && i.ExpiresAt <= now).ToListAsync(cancellationToken))
        {
            due.ExpireIfDue(now);
        }

        if (await directory.IsActiveMemberByEmailAsync(workspace.Id, email, cancellationToken))
        {
            return WorkspaceErrors.AlreadyMember;
        }

        if (await invitations.AnyAsync(i => i.Email == email && i.Status == InvitationStatus.Pending && i.ExpiresAt > now, cancellationToken))
        {
            return WorkspaceErrors.InvitationAlreadyPending;
        }

        var pending = await invitations.CountAsync(i => i.Status == InvitationStatus.Pending && i.ExpiresAt > now, cancellationToken);
        var canInvite = workspace.EnsureCanInvite(pending);
        if (canInvite.IsFailure)
        {
            return canInvite.Error;
        }

        if (await invitations.CountAsync(i => i.CreatedAt > now.AddDays(-1), cancellationToken) >= DailyLimit)
        {
            return DailyLimitReached;
        }

        var (raw, hash) = InvitationTokens.Generate();
        var invitation = Invitation.Create(workspace.Id, email, command.Role, command.Relationship, hash, currentUser.UserId!.Value, now);
        if (invitation.IsFailure)
        {
            return invitation.Error;
        }

        invitations.Add(invitation.Value);
        await db.SaveChangesAsync(cancellationToken);

        var inviter = workspace.ActiveMembers.First(m => m.UserId == currentUser.UserId).DisplayName;
        await notifier.SendAsync(email, workspace.Name, inviter, raw, cancellationToken);
        await audit.RecordAsync(
            new AuditEntry(AuditActions.InvitationSent, nameof(Invitation), invitation.Value.Id, new Dictionary<string, string> { ["role"] = command.Role.ToString() }),
            cancellationToken);
        return invitation.Value.Id;
    }
}

// ---------- Reenviar / revogar ----------

[RequiresPermission(Permission.MembersManage)]
public sealed record ResendInvitationCommand(Guid InvitationId) : ICommand<Result>;

public sealed class ResendInvitationHandler(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IInvitationNotifier notifier,
    IAuditService audit,
    TimeProvider clock) : ICommandHandler<ResendInvitationCommand, Result>
{
    public async Task<Result> Handle(ResendInvitationCommand command, CancellationToken cancellationToken)
    {
        var invitation = await db.Set<Invitation>().SingleOrDefaultAsync(i => i.Id == command.InvitationId, cancellationToken);
        if (invitation is null)
        {
            return Error.NotFound("Invitation.NotFound", "Convite não encontrado.");
        }

        var (raw, hash) = InvitationTokens.Generate();
        var renewed = invitation.Renew(hash, clock.GetUtcNow());
        if (renewed.IsFailure)
        {
            return renewed;
        }

        await db.SaveChangesAsync(cancellationToken);
        var workspace = await db.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == tenant.WorkspaceId, cancellationToken);
        var inviter = workspace.ActiveMembers.First(m => m.UserId == currentUser.UserId).DisplayName;
        await notifier.SendAsync(invitation.Email, workspace.Name, inviter, raw, cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.InvitationResent, nameof(Invitation), invitation.Id), cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permission.MembersManage)]
public sealed record RevokeInvitationCommand(Guid InvitationId) : ICommand<Result>;

public sealed class RevokeInvitationHandler(IAppDbContext db, IAuditService audit, TimeProvider clock) : ICommandHandler<RevokeInvitationCommand, Result>
{
    public async Task<Result> Handle(RevokeInvitationCommand command, CancellationToken cancellationToken)
    {
        var invitation = await db.Set<Invitation>().SingleOrDefaultAsync(i => i.Id == command.InvitationId, cancellationToken);
        if (invitation is null)
        {
            return Error.NotFound("Invitation.NotFound", "Convite não encontrado.");
        }

        var revoked = invitation.Revoke(clock.GetUtcNow());
        if (revoked.IsFailure)
        {
            return revoked;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.InvitationRevoked, nameof(Invitation), invitation.Id), cancellationToken);
        return Result.Success();
    }
}

// ---------- Aceitar ----------

/// <summary>Aceite pelo link do e-mail (FIN-010).</summary>
public sealed record AcceptInvitationByTokenCommand(string Token) : ICommand<Result<Guid>>;

/// <summary>
/// Convites pendentes para o e-mail confirmado de quem está logado, em qualquer espaço (para avisar no Início e no
/// seletor de espaços). Não exige espaço atual.
/// </summary>
public sealed record GetMyInvitationsQuery : IQuery<Result<IReadOnlyList<PendingInvitation>>>;

public sealed class GetMyInvitationsHandler(IWorkspaceDirectory directory, ICurrentUser currentUser, IUserAccountReader accounts, TimeProvider clock)
    : IQueryHandler<GetMyInvitationsQuery, Result<IReadOnlyList<PendingInvitation>>>
{
    public async Task<Result<IReadOnlyList<PendingInvitation>>> Handle(GetMyInvitationsQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || await accounts.GetAsync(userId, cancellationToken) is not { EmailConfirmed: true } account)
        {
            return Result.Success<IReadOnlyList<PendingInvitation>>([]);
        }

        var invitations = await directory.GetPendingInvitationsForEmailAsync(account.Email, clock.GetUtcNow(), cancellationToken);
        var mine = await directory.GetMembershipsAsync(userId, cancellationToken);
        return Result.Success<IReadOnlyList<PendingInvitation>>([.. invitations.Where(i => mine.All(m => m.WorkspaceId != i.WorkspaceId))]);
    }
}

/// <summary>Aceite pela lista de convites pendentes do usuário logado (e-mail confirmado igual ao convidado).</summary>
public sealed record AcceptInvitationCommand(Guid InvitationId) : ICommand<Result<Guid>>;

public sealed class AcceptInvitationHandlers(
    IWorkspaceDirectory directory,
    IWorkspaceScopeRunner scopes,
    ICurrentUser currentUser,
    IUserAccountReader accounts,
    TimeProvider clock)
    : ICommandHandler<AcceptInvitationByTokenCommand, Result<Guid>>, ICommandHandler<AcceptInvitationCommand, Result<Guid>>
{
    public static readonly Error InvalidInvitation = Error.NotFound("Invitation.Invalid", "Este convite não existe ou não é mais válido.");
    public static readonly Error EmailNotConfirmed = Error.Forbidden("Invitation.EmailNotConfirmed", "Confirme seu e-mail antes de aceitar o convite.");

    public async Task<Result<Guid>> Handle(AcceptInvitationByTokenCommand command, CancellationToken cancellationToken)
    {
        var invitation = string.IsNullOrWhiteSpace(command.Token)
            ? null
            : await directory.FindInvitationByTokenHashAsync(InvitationTokens.Hash(command.Token.Trim()), cancellationToken);
        return invitation is null ? InvalidInvitation : await AcceptAsync(invitation.WorkspaceId, invitation.Id, cancellationToken);
    }

    public async Task<Result<Guid>> Handle(AcceptInvitationCommand command, CancellationToken cancellationToken)
    {
        var account = currentUser.UserId is { } id ? await accounts.GetAsync(id, cancellationToken) : null;
        if (account is null)
        {
            return InvalidInvitation;
        }

        var mine = await directory.GetPendingInvitationsForEmailAsync(account.Email, clock.GetUtcNow(), cancellationToken);
        var invitation = mine.FirstOrDefault(i => i.InvitationId == command.InvitationId);
        return invitation is null ? InvalidInvitation : await AcceptAsync(invitation.WorkspaceId, invitation.InvitationId, cancellationToken);
    }

    private async Task<Result<Guid>> AcceptAsync(Guid workspaceId, Guid invitationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || await accounts.GetAsync(userId, cancellationToken) is not { } account)
        {
            return Error.Unauthorized("Auth.Required", "Entre na sua conta para aceitar o convite.");
        }

        if (!account.EmailConfirmed)
        {
            return EmailNotConfirmed;
        }

        var now = clock.GetUtcNow();

        // A gravação acontece no tenant do workspace que convidou, não no do convidado.
        return await scopes.RunAsync(workspaceId, async services =>
        {
            var db = services.GetRequiredService<IAppDbContext>();
            var invitation = await db.Set<Invitation>().SingleAsync(i => i.Id == invitationId, cancellationToken);
            var workspace = await db.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == workspaceId, cancellationToken);

            if (invitation.ExpireIfDue(now))
            {
                await db.SaveChangesAsync(cancellationToken);
                return Result.Failure<Guid>(WorkspaceErrors.InvitationExpired);
            }

            var accepted = invitation.Accept(userId, account.Email, now);
            if (accepted.IsFailure)
            {
                return Result.Failure<Guid>(accepted.Error);
            }

            var joined = workspace.AddMember(userId, account.FullName, invitation.Role, invitation.Relationship, now);
            if (joined.IsFailure)
            {
                return Result.Failure<Guid>(joined.Error);
            }

            await db.SaveChangesAsync(cancellationToken);
            await services.GetRequiredService<IAuditService>().RecordAsync(
                new AuditEntry(AuditActions.InvitationAccepted, nameof(Invitation), invitation.Id, ActorUserId: userId),
                cancellationToken);
            return Result.Success(workspaceId);
        }, cancellationToken);
    }
}

// ---------- Listar ----------

public sealed record MemberView(Guid MemberId, Guid? UserId, string DisplayName, WorkspaceRole Role, MemberRelationship Relationship, DateTimeOffset JoinedAt, bool IsMe);

public sealed record InvitationView(Guid InvitationId, string Email, WorkspaceRole Role, DateTimeOffset ExpiresAt);

public sealed record MembersOverview(
    string WorkspaceName,
    WorkspaceType Type,
    WorkspaceRole MyRole,
    IReadOnlyList<MemberView> Members,
    IReadOnlyList<InvitationView> PendingInvitations,
    int MaxMembers,
    Guid? PendingOwnerMemberId = null,
    bool TransferRequiresCard = false);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetMembersQuery : IQuery<Result<MembersOverview>>;

public sealed class GetMembersHandler(IAppDbContext db, ITenantContext tenant, ICurrentUser currentUser, CurrentMembership membership, TimeProvider clock)
    : IQueryHandler<GetMembersQuery, Result<MembersOverview>>
{
    public async Task<Result<MembersOverview>> Handle(GetMembersQuery query, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var workspace = await db.Set<Workspace>().AsNoTracking().Include(w => w.Members).SingleAsync(w => w.Id == tenant.WorkspaceId, cancellationToken);
        var invitations = await db.Set<Invitation>().AsNoTracking()
            .Where(i => i.Status == InvitationStatus.Pending && i.ExpiresAt > now)
            .OrderBy(i => i.CreatedAt)
            .Select(i => new InvitationView(i.Id, i.Email, i.Role, i.ExpiresAt))
            .ToListAsync(cancellationToken);

        var members = workspace.ActiveMembers
            .OrderBy(m => m.Role).ThenBy(m => m.DisplayName)
            .Select(m => new MemberView(m.Id, m.UserId, m.DisplayName, m.Role, m.Relationship, m.JoinedAt, m.UserId == currentUser.UserId))
            .ToList();

        // FIN-013: com assinatura vigente, quem aceita a propriedade precisa cadastrar o próprio cartão.
        var hasSubscription = await db.Set<Subscription>()
            .AnyAsync(s => s.Status != SubscriptionStatus.Expired && s.Status != SubscriptionStatus.Canceled, cancellationToken);
        return new MembersOverview(
            workspace.Name, workspace.Type, membership.Role!.Value, members, invitations, Workspace.MaxMembers, workspace.PendingOwnerMemberId, hasSubscription);
    }
}

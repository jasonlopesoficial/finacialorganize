using System.Net;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

public sealed class InvitationTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db, configureServices: ActingAs.Enable);
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família Lopes");
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Owner_invites_and_invitee_accepts_through_the_email_link()
    {
        var ct = TestContext.Current.CancellationToken;
        var sent = await InviteAsync(_owner.Id, "conjuge@exemplo.com", WorkspaceRole.Member);
        sent.IsSuccess.ShouldBeTrue();

        var email = _factory.Emails.LastTo("conjuge@exemplo.com");
        email.Subject.ShouldContain("Família Lopes");
        var link = CapturingEmailSender.ActionLink(email);
        link.ShouldContain("/convite?token=");

        var invitee = await CreateAsync(_factory, "conjuge@exemplo.com", withWorkspace: false);
        var client = Client(_factory);
        await LoginAsync(client, "conjuge@exemplo.com", Password);
        var relative = new Uri(link).PathAndQuery.TrimStart('/');
        (await SsrForm.ReadHtmlAsync(await client.GetAsync(new Uri(relative, UriKind.Relative), ct), ct)).ShouldContain("Família Lopes");

        var accept = await SsrForm.PostAsync(client, relative, "accept-invitation", new Dictionary<string, string> { ["token"] = Token(link) }, ct);
        accept.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        await using var read = db.CreateContext(_family.Id);
        var member = await read.Set<WorkspaceMember>().SingleAsync(m => m.UserId == invitee.Id, ct);
        member.Role.ShouldBe(WorkspaceRole.Member);
        (await read.Set<Invitation>().SingleAsync(ct)).Status.ShouldBe(InvitationStatus.Accepted);
        (await read.AuditLogs.AnyAsync(a => a.Action == "workspace.invitation.accepted", ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Invitation_for_another_email_cannot_be_accepted()
    {
        var ct = TestContext.Current.CancellationToken;
        await InviteAsync(_owner.Id, "conjuge@exemplo.com", WorkspaceRole.Member);
        var link = CapturingEmailSender.ActionLink(_factory.Emails.LastTo("conjuge@exemplo.com"));
        await CreateAsync(_factory, "intruso@exemplo.com", withWorkspace: false);
        var client = Client(_factory);
        await LoginAsync(client, "intruso@exemplo.com", Password);

        var response = await SsrForm.PostAsync(client, new Uri(link).PathAndQuery.TrimStart('/'), "accept-invitation",
            new Dictionary<string, string> { ["token"] = Token(link) }, ct);

        (await SsrForm.ReadHtmlAsync(response, ct)).ShouldContain("Este convite foi enviado para outro e-mail");
    }

    [Fact]
    public async Task Member_cannot_invite_and_admin_cannot_invite_admins()
    {
        var member = await JoinAsync("membro@exemplo.com", WorkspaceRole.Member);
        var admin = await JoinAsync("admin@exemplo.com", WorkspaceRole.Admin);

        (await InviteAsync(member.Id, "x@exemplo.com", WorkspaceRole.Viewer)).Error.Code.ShouldBe("Workspace.PermissionDenied");
        (await InviteAsync(admin.Id, "y@exemplo.com", WorkspaceRole.Admin)).Error.ShouldBe(WorkspaceErrors.OnlyOwnerManagesAdmins);
        (await InviteAsync(admin.Id, "y@exemplo.com", WorkspaceRole.Viewer)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Pending_invitations_count_towards_the_limit_of_six()
    {
        for (var i = 1; i <= 5; i++)
        {
            (await InviteAsync(_owner.Id, $"p{i}@exemplo.com", WorkspaceRole.Member)).IsSuccess.ShouldBeTrue();
        }

        (await InviteAsync(_owner.Id, "p6@exemplo.com", WorkspaceRole.Member)).Error.ShouldBe(WorkspaceErrors.MemberLimitReached);
    }

    [Fact]
    public async Task Duplicate_pending_invitation_and_individual_workspace_are_rejected()
    {
        await InviteAsync(_owner.Id, "conjuge@exemplo.com", WorkspaceRole.Member);
        (await InviteAsync(_owner.Id, "CONJUGE@exemplo.com", WorkspaceRole.Member)).Error.ShouldBe(WorkspaceErrors.InvitationAlreadyPending);

        var solo = await CreateAsync(_factory, "solo@exemplo.com", withWorkspace: false);
        var personal = await TestWorkspaces.CreateAsync(db, solo.Id, "Pessoal", WorkspaceType.Individual);
        await using var scope = ActingAs.Scope(_factory, solo.Id, personal.Id);
        (await scope.HandleAsync<SendInvitationCommand, Result<Guid>>(new SendInvitationCommand("a@exemplo.com", WorkspaceRole.Member, MemberRelationship.Spouse)))
            .Error.ShouldBe(WorkspaceErrors.IndividualCannotInvite);
    }

    [Fact]
    public async Task Revoked_invitation_link_is_invalid()
    {
        var ct = TestContext.Current.CancellationToken;
        var sent = await InviteAsync(_owner.Id, "conjuge@exemplo.com", WorkspaceRole.Member);
        var link = CapturingEmailSender.ActionLink(_factory.Emails.LastTo("conjuge@exemplo.com"));
        await using (var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await scope.HandleAsync<RevokeInvitationCommand, Result>(new RevokeInvitationCommand(sent.Value))).IsSuccess.ShouldBeTrue();
        }

        var html = await SsrForm.ReadHtmlAsync(await Client(_factory).GetAsync(new Uri(new Uri(link).PathAndQuery.TrimStart('/'), UriKind.Relative), ct), ct);

        html.ShouldContain("Convite inválido");
    }

    [Fact]
    public async Task Invited_user_without_link_sees_and_accepts_invitation_in_onboarding()
    {
        var ct = TestContext.Current.CancellationToken;
        await InviteAsync(_owner.Id, "conjuge@exemplo.com", WorkspaceRole.Viewer);
        await CreateAsync(_factory, "conjuge@exemplo.com", withWorkspace: false);
        var client = Client(_factory);
        await LoginAsync(client, "conjuge@exemplo.com", Password);

        var onboarding = await client.GetStringAsync(new Uri("onboarding/workspace", UriKind.Relative), ct);
        onboarding.ShouldContain("Alguém já convidou você");

        await using var read = db.CreateContext(_family.Id);
        var invitationId = (await read.Set<Invitation>().SingleAsync(ct)).Id;
        var accepted = await SsrForm.PostAsync(client, "onboarding/workspace", $"accept-{invitationId:N}", new Dictionary<string, string>(), ct);

        accepted.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task User_who_already_has_a_workspace_sees_the_invitation_in_the_app_and_accepts_it()
    {
        await InviteAsync(_owner.Id, "conjuge@exemplo.com", WorkspaceRole.Member);
        var spouse = await CreateAsync(_factory, "conjuge@exemplo.com", withWorkspace: false);
        var own = await TestWorkspaces.CreateAsync(db, spouse.Id, "Espaço do cônjuge", WorkspaceType.Individual);

        await using var scope = ActingAs.Scope(_factory, spouse.Id, own.Id);
        var pending = (await scope.HandleQueryAsync<GetMyInvitationsQuery, Result<IReadOnlyList<PendingInvitation>>>(new GetMyInvitationsQuery())).Value;
        var invitation = pending.ShouldHaveSingleItem();
        invitation.WorkspaceName.ShouldBe("Família Lopes");

        (await scope.HandleAsync<AcceptInvitationCommand, Result<Guid>>(new AcceptInvitationCommand(invitation.InvitationId))).Value.ShouldBe(_family.Id);
        (await scope.HandleQueryAsync<GetMyInvitationsQuery, Result<IReadOnlyList<PendingInvitation>>>(new GetMyInvitationsQuery())).Value.ShouldBeEmpty();
    }

    private async Task<Result<Guid>> InviteAsync(Guid actor, string email, WorkspaceRole role)
    {
        await using var scope = ActingAs.Scope(_factory, actor, _family.Id);
        return await scope.HandleAsync<SendInvitationCommand, Result<Guid>>(new SendInvitationCommand(email, role, MemberRelationship.Adult));
    }

    private async Task<ApplicationUser> JoinAsync(string email, WorkspaceRole role)
    {
        var user = await CreateAsync(_factory, email, withWorkspace: false);
        await using var context = db.CreateContext(_family.Id);
        var workspace = await context.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == _family.Id, TestContext.Current.CancellationToken);
        workspace.AddMember(user.Id, email, role, MemberRelationship.Adult, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return user;
    }

    private static string Token(string link) => Uri.UnescapeDataString(new Uri(link).Query.Split("token=")[1]);
}

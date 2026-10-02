using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

public sealed class MemberManagementTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db, configureServices: ActingAs.Enable);
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família");
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Removed_member_loses_access_on_the_next_operation()
    {
        var (ana, anaMemberId) = await JoinAsync("ana@exemplo.com", WorkspaceRole.Member);

        // Mesmo escopo (como um circuito Blazor aberto): o papel é reconsultado a cada operação.
        await using var anaSession = ActingAs.Scope(_factory, ana.Id, _family.Id);
        (await QueryAsync(anaSession)).IsSuccess.ShouldBeTrue();

        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await owner.HandleAsync<RemoveMemberCommand, Result>(new RemoveMemberCommand(anaMemberId))).IsSuccess.ShouldBeTrue();
        }

        (await QueryAsync(anaSession)).Error.Code.ShouldBe("Workspace.AccessDenied");
        await using var read = db.CreateContext(_family.Id);
        (await read.AuditLogs.AnyAsync(a => a.Action == "workspace.member.removed", TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task Admin_cannot_remove_another_admin_but_owner_can()
    {
        var (admin, _) = await JoinAsync("admin@exemplo.com", WorkspaceRole.Admin);
        var (_, otherAdminId) = await JoinAsync("outro@exemplo.com", WorkspaceRole.Admin);

        await using (var scope = ActingAs.Scope(_factory, admin.Id, _family.Id))
        {
            (await scope.HandleAsync<RemoveMemberCommand, Result>(new RemoveMemberCommand(otherAdminId))).Error.ShouldBe(WorkspaceErrors.OnlyOwnerManagesAdmins);
        }

        await using var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        (await owner.HandleAsync<RemoveMemberCommand, Result>(new RemoveMemberCommand(otherAdminId))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Owner_promotes_member_and_viewer_cannot_manage()
    {
        var (_, memberId) = await JoinAsync("ana@exemplo.com", WorkspaceRole.Member);
        var (viewer, _) = await JoinAsync("vera@exemplo.com", WorkspaceRole.Viewer);

        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await owner.HandleAsync<ChangeMemberRoleCommand, Result>(new ChangeMemberRoleCommand(memberId, WorkspaceRole.Admin))).IsSuccess.ShouldBeTrue();
        }

        await using var viewerScope = ActingAs.Scope(_factory, viewer.Id, _family.Id);
        (await viewerScope.HandleAsync<ChangeMemberRoleCommand, Result>(new ChangeMemberRoleCommand(memberId, WorkspaceRole.Viewer)))
            .Error.Code.ShouldBe("Workspace.PermissionDenied");
    }

    private static Task<Result<MembersOverview>> QueryAsync(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IQueryHandler<GetMembersQuery, Result<MembersOverview>>>()
            .Handle(new GetMembersQuery(), TestContext.Current.CancellationToken);

    private async Task<(ApplicationUser User, Guid MemberId)> JoinAsync(string email, WorkspaceRole role)
    {
        var user = await CreateAsync(_factory, email, withWorkspace: false);
        await using var context = db.CreateContext(_family.Id);
        var workspace = await context.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == _family.Id, TestContext.Current.CancellationToken);
        var member = workspace.AddMember(user.Id, email, role, MemberRelationship.Adult, DateTimeOffset.UtcNow).Value;
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (user, member.Id);
    }
}

using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence.Interceptors;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

/// <summary>
/// FIN-103: nenhuma leitura ou gravação atravessa workspaces. Base para as entidades financeiras: cada nova entidade
/// <c>IWorkspaceOwned</c> deve ganhar cenários equivalentes aqui.
/// </summary>
public sealed class TenantIsolationTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly FinancialAppFactory _factory = new(db);
    private Workspace _a = null!;
    private Workspace _b = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        var ana = await CreateAsync(_factory, "ana@exemplo.com", withWorkspace: false);
        var bruno = await CreateAsync(_factory, "bruno@exemplo.com", withWorkspace: false);
        var carla = await CreateAsync(_factory, "carla@exemplo.com", withWorkspace: false);
        _a = await TestWorkspaces.CreateAsync(db, ana.Id, "Workspace A", members: (carla.Id, WorkspaceRole.Member));
        _b = await TestWorkspaces.CreateAsync(db, bruno.Id, "Workspace B");
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Queries_only_see_the_current_workspace()
    {
        await using var context = db.CreateContext(_a.Id);

        var members = await context.Set<WorkspaceMember>().ToListAsync(TestContext.Current.CancellationToken);

        members.ShouldAllBe(m => m.WorkspaceId == _a.Id);
        members.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Fetching_another_workspace_record_by_id_returns_nothing()
    {
        var foreignMemberId = _b.Members.Single().Id;
        await using var context = db.CreateContext(_a.Id);

        var found = await context.Set<WorkspaceMember>().SingleOrDefaultAsync(m => m.Id == foreignMemberId, TestContext.Current.CancellationToken);

        found.ShouldBeNull();
    }

    [Fact]
    public async Task Without_tenant_nothing_is_visible()
    {
        await using var context = db.CreateContext();

        (await context.Set<WorkspaceMember>().AnyAsync(TestContext.Current.CancellationToken)).ShouldBeFalse();
        (await context.Set<Invitation>().AnyAsync(TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task Writing_into_another_existing_workspace_is_rejected()
    {
        await using var context = db.CreateContext(_a.Id);
        var invitation = Invitation.Create(_b.Id, "x@exemplo.com", WorkspaceRole.Member, MemberRelationship.Adult, new byte[32], _b.OwnerUserId, Now).Value;
        context.Add(invitation);

        await Should.ThrowAsync<TenantIsolationException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Modifying_another_workspace_record_is_rejected()
    {
        await using var other = db.CreateContext(_b.Id);
        var foreign = await other.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == _b.Id, TestContext.Current.CancellationToken);

        await using var context = db.CreateContext(_a.Id);
        context.Attach(foreign);
        foreign.Rename("Invadido");
        context.Entry(foreign.Members.Single()).Property(nameof(WorkspaceMember.DisplayName)).CurrentValue = "Invadido";
        context.Entry(foreign.Members.Single()).Property(nameof(WorkspaceMember.DisplayName)).IsModified = true;

        await Should.ThrowAsync<TenantIsolationException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }
}

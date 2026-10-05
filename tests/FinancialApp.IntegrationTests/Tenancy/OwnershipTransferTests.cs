using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

/// <summary>FIN-013: transferência de propriedade com aceite e troca de quem paga a assinatura.</summary>
public sealed class OwnershipTransferTests(PostgresFixture db) : IAsyncLifetime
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
    public async Task Admin_accepts_with_own_card_and_becomes_owner_paying_the_subscription()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, anaMemberId) = await JoinAsync("ana@exemplo.com", WorkspaceRole.Admin);

        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await owner.HandleAsync<RequestOwnershipTransferCommand, Result>(new RequestOwnershipTransferCommand(anaMemberId))).IsSuccess.ShouldBeTrue();
        }

        await using (var anaScope = ActingAs.Scope(_factory, ana.Id, _family.Id))
        {
            var overview = (await QueryAsync(anaScope)).Value;
            overview.PendingOwnerMemberId.ShouldBe(anaMemberId);
            overview.TransferRequiresCard.ShouldBeTrue();

            (await anaScope.HandleAsync<AcceptOwnershipTransferCommand, Result>(new AcceptOwnershipTransferCommand(null)))
                .Error.Code.ShouldBe("Workspace.TransferNeedsPaymentMethod");
            (await anaScope.HandleAsync<AcceptOwnershipTransferCommand, Result>(new AcceptOwnershipTransferCommand("fake_tok_master_ok"))).IsSuccess.ShouldBeTrue();
        }

        await using var read = db.CreateContext(_family.Id);
        var workspace = await read.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == _family.Id, ct);
        workspace.OwnerUserId.ShouldBe(ana.Id);
        workspace.PendingOwnerMemberId.ShouldBeNull();
        workspace.RoleOf(ana.Id).ShouldBe(WorkspaceRole.Owner);
        workspace.RoleOf(_owner.Id).ShouldBe(WorkspaceRole.Admin);

        var subscription = await read.Set<Subscription>().SingleAsync(ct);
        subscription.PayerUserId.ShouldBe(ana.Id);
        subscription.PaymentMethod.Last4.ShouldBe("4444");
        (await read.AuditLogs.AnyAsync(a => a.Action == "workspace.ownership.transferred", ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Only_owner_proposes_and_only_to_an_admin()
    {
        var (admin, adminMemberId) = await JoinAsync("admin@exemplo.com", WorkspaceRole.Admin);
        var (_, memberId) = await JoinAsync("bia@exemplo.com", WorkspaceRole.Member);

        await using (var adminScope = ActingAs.Scope(_factory, admin.Id, _family.Id))
        {
            (await adminScope.HandleAsync<RequestOwnershipTransferCommand, Result>(new RequestOwnershipTransferCommand(adminMemberId)))
                .Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        (await owner.HandleAsync<RequestOwnershipTransferCommand, Result>(new RequestOwnershipTransferCommand(memberId)))
            .Error.ShouldBe(WorkspaceErrors.TransferNeedsAdmin);
    }

    [Fact]
    public async Task Someone_else_cannot_accept_and_demoting_the_target_cancels_the_proposal()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, anaMemberId) = await JoinAsync("ana@exemplo.com", WorkspaceRole.Admin);
        var (other, _) = await JoinAsync("outro@exemplo.com", WorkspaceRole.Admin);

        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await owner.HandleAsync<RequestOwnershipTransferCommand, Result>(new RequestOwnershipTransferCommand(anaMemberId))).IsSuccess.ShouldBeTrue();
        }

        await using (var otherScope = ActingAs.Scope(_factory, other.Id, _family.Id))
        {
            (await otherScope.HandleAsync<AcceptOwnershipTransferCommand, Result>(new AcceptOwnershipTransferCommand("fake_tok_visa_ok")))
                .Error.ShouldBe(WorkspaceErrors.NoPendingTransfer);
        }

        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await owner.HandleAsync<ChangeMemberRoleCommand, Result>(new ChangeMemberRoleCommand(anaMemberId, WorkspaceRole.Member))).IsSuccess.ShouldBeTrue();
        }

        await using var read = db.CreateContext(_family.Id);
        var workspace = await read.Set<Workspace>().SingleAsync(w => w.Id == _family.Id, ct);
        workspace.PendingOwnerMemberId.ShouldBeNull();
        workspace.OwnerUserId.ShouldBe(_owner.Id);
        (await read.Set<Subscription>().SingleAsync(ct)).PayerUserId.ShouldBe(_owner.Id);
    }

    [Fact]
    public async Task Target_declines_and_owner_keeps_everything()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, anaMemberId) = await JoinAsync("ana@exemplo.com", WorkspaceRole.Admin);

        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await owner.HandleAsync<RequestOwnershipTransferCommand, Result>(new RequestOwnershipTransferCommand(anaMemberId))).IsSuccess.ShouldBeTrue();
        }

        await using (var anaScope = ActingAs.Scope(_factory, ana.Id, _family.Id))
        {
            (await anaScope.HandleAsync<DeclineOwnershipTransferCommand, Result>(new DeclineOwnershipTransferCommand())).IsSuccess.ShouldBeTrue();
            (await anaScope.HandleAsync<AcceptOwnershipTransferCommand, Result>(new AcceptOwnershipTransferCommand("fake_tok_visa_ok")))
                .Error.ShouldBe(WorkspaceErrors.NoPendingTransfer);
        }

        await using var read = db.CreateContext(_family.Id);
        (await read.Set<Workspace>().SingleAsync(w => w.Id == _family.Id, ct)).OwnerUserId.ShouldBe(_owner.Id);
    }

    [Fact]
    public async Task Proposal_in_another_workspace_cannot_be_accepted_from_here()
    {
        var (ana, anaMemberId) = await JoinAsync("ana@exemplo.com", WorkspaceRole.Admin);
        var other = await TestWorkspaces.CreateAsync(db, ana.Id, "Espaço da Ana");

        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            (await owner.HandleAsync<RequestOwnershipTransferCommand, Result>(new RequestOwnershipTransferCommand(anaMemberId))).IsSuccess.ShouldBeTrue();
        }

        // Ana, no próprio espaço, não enxerga nem aceita a proposta da família.
        await using var anaElsewhere = ActingAs.Scope(_factory, ana.Id, other.Id);
        (await QueryAsync(anaElsewhere)).Value.PendingOwnerMemberId.ShouldBeNull();
        (await anaElsewhere.HandleAsync<AcceptOwnershipTransferCommand, Result>(new AcceptOwnershipTransferCommand("fake_tok_visa_ok")))
            .Error.ShouldBe(WorkspaceErrors.NoPendingTransfer);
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

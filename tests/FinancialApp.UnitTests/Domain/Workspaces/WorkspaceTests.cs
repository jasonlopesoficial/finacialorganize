using FinancialApp.Domain.Workspaces;

namespace FinancialApp.UnitTests.Domain.Workspaces;

public sealed class WorkspaceTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.CreateVersion7();

    [Fact]
    public void Create_makes_the_creator_the_single_owner_and_raises_event()
    {
        var workspace = Workspace.Create("  Família Lopes  ", WorkspaceType.Family, Owner, "Jason", Now).Value;

        workspace.Name.ShouldBe("Família Lopes");
        workspace.TimeZoneId.ShouldBe("America/Sao_Paulo");
        workspace.Currency.ShouldBe("BRL");
        var owner = workspace.ActiveMembers.ShouldHaveSingleItem();
        owner.Role.ShouldBe(WorkspaceRole.Owner);
        owner.UserId.ShouldBe(Owner);
        owner.WorkspaceId.ShouldBe(workspace.Id);
        workspace.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<WorkspaceCreated>();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" a ")]
    [InlineData("1234567890123456789012345678901234567890123456789012345678901")]
    public void Name_must_have_2_to_60_characters(string name) =>
        Workspace.Create(name, WorkspaceType.Individual, Owner, "Jason", Now).Error.ShouldBe(WorkspaceErrors.InvalidName);

    [Fact]
    public void Individual_workspace_cannot_invite()
    {
        var workspace = Workspace.Create("Pessoal", WorkspaceType.Individual, Owner, "Jason", Now).Value;

        workspace.EnsureCanInvite(0).Error.ShouldBe(WorkspaceErrors.IndividualCannotInvite);
        workspace.AddMember(Guid.CreateVersion7(), "Ana", WorkspaceRole.Member, MemberRelationship.Spouse, Now).Error
            .ShouldBe(WorkspaceErrors.IndividualCannotInvite);
    }

    [Fact]
    public void Pending_invitations_count_towards_the_six_member_limit()
    {
        var workspace = Family();
        for (var i = 0; i < 3; i++)
        {
            workspace.AddMember(Guid.CreateVersion7(), $"Pessoa {i}", WorkspaceRole.Member, MemberRelationship.Adult, Now);
        }

        workspace.EnsureCanInvite(1).IsSuccess.ShouldBeTrue("4 membros + 1 pendente = 5");
        workspace.EnsureCanInvite(2).Error.ShouldBe(WorkspaceErrors.MemberLimitReached);
    }

    [Fact]
    public void Owner_cannot_be_removed_or_changed_and_nobody_changes_own_role()
    {
        var workspace = Family();
        var owner = workspace.ActiveMembers.Single();
        var admin = workspace.AddMember(Guid.CreateVersion7(), "Ana", WorkspaceRole.Admin, MemberRelationship.Spouse, Now).Value;

        workspace.RemoveMember(admin.UserId!.Value, owner.Id, Now).Error.ShouldBe(WorkspaceErrors.OwnerIsImmutable);
        workspace.ChangeRole(admin.UserId!.Value, owner.Id, WorkspaceRole.Viewer).Error.ShouldBe(WorkspaceErrors.OwnerIsImmutable);
        workspace.ChangeRole(admin.UserId!.Value, admin.Id, WorkspaceRole.Member).Error.ShouldBe(WorkspaceErrors.CannotChangeOwnRole);
        workspace.ChangeRole(Owner, admin.Id, WorkspaceRole.Owner).Error.ShouldBe(WorkspaceErrors.OwnerRoleNotAssignable);
    }

    [Fact]
    public void Only_owner_manages_admins()
    {
        var workspace = Family();
        var admin = workspace.AddMember(Guid.CreateVersion7(), "Ana", WorkspaceRole.Admin, MemberRelationship.Spouse, Now).Value;
        var otherAdmin = workspace.AddMember(Guid.CreateVersion7(), "Bia", WorkspaceRole.Admin, MemberRelationship.Adult, Now).Value;
        var member = workspace.AddMember(Guid.CreateVersion7(), "Caio", WorkspaceRole.Member, MemberRelationship.Adult, Now).Value;

        workspace.RemoveMember(admin.UserId!.Value, otherAdmin.Id, Now).Error.ShouldBe(WorkspaceErrors.OnlyOwnerManagesAdmins);
        workspace.ChangeRole(admin.UserId!.Value, member.Id, WorkspaceRole.Admin).Error.ShouldBe(WorkspaceErrors.OnlyOwnerManagesAdmins);
        workspace.ChangeRole(admin.UserId!.Value, member.Id, WorkspaceRole.Viewer).IsSuccess.ShouldBeTrue();
        workspace.ChangeRole(Owner, member.Id, WorkspaceRole.Admin).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Removed_member_keeps_history_and_raises_event()
    {
        var workspace = Family();
        var member = workspace.AddMember(Guid.CreateVersion7(), "Ana", WorkspaceRole.Member, MemberRelationship.Spouse, Now).Value;
        workspace.ClearDomainEvents();

        workspace.RemoveMember(Owner, member.Id, Now).IsSuccess.ShouldBeTrue();

        member.Status.ShouldBe(MemberStatus.Removed);
        workspace.Members.ShouldContain(member, "registro permanece para histórico");
        workspace.IsActiveMember(member.UserId!.Value).ShouldBeFalse();
        workspace.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<WorkspaceMemberRemoved>();
    }

    [Fact]
    public void Family_converts_back_to_individual_only_when_alone()
    {
        var workspace = Family();
        workspace.AddMember(Guid.CreateVersion7(), "Ana", WorkspaceRole.Member, MemberRelationship.Spouse, Now);

        workspace.ConvertToIndividual().Error.ShouldBe(WorkspaceErrors.CannotDowngradeWithMembers);
    }

    private static Workspace Family() => Workspace.Create("Família", WorkspaceType.Family, Owner, "Jason", Now).Value;

    [Fact]
    public void Only_the_owner_requests_and_cancels_deletion()
    {
        var workspace = Workspace.Create("Família Lopes", WorkspaceType.Family, Owner, "Jason", Now).Value;
        var ana = Guid.CreateVersion7();
        var admin = workspace.AddMember(ana, "Ana", WorkspaceRole.Admin, MemberRelationship.Spouse, Now).Value;
        workspace.RequestOwnershipTransfer(Owner, admin.Id, Now).IsSuccess.ShouldBeTrue();

        workspace.RequestDeletion(ana, Now).Error.ShouldBe(WorkspaceErrors.OnlyOwnerDeletes);
        workspace.RequestDeletion(Owner, Now).IsSuccess.ShouldBeTrue();
        workspace.Status.ShouldBe(WorkspaceStatus.PendingDeletion);
        workspace.DeletionRequestedAt.ShouldBe(Now);
        workspace.PendingOwnerMemberId.ShouldBeNull("pedir a exclusão desfaz a transferência pendente");
        workspace.RequestDeletion(Owner, Now).Error.ShouldBe(WorkspaceErrors.DeletionAlreadyRequested);

        workspace.CancelDeletion(ana).Error.ShouldBe(WorkspaceErrors.OnlyOwnerDeletes);
        workspace.CancelDeletion(Owner).IsSuccess.ShouldBeTrue();
        workspace.Status.ShouldBe(WorkspaceStatus.Active);
        workspace.DeletionRequestedAt.ShouldBeNull();
        workspace.CancelDeletion(Owner).Error.ShouldBe(WorkspaceErrors.NoDeletionRequested);
    }
}

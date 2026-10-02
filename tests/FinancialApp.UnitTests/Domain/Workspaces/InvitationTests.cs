using FinancialApp.Domain.Workspaces;

namespace FinancialApp.UnitTests.Domain.Workspaces;

public sealed class InvitationTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Expires_in_seven_days_and_normalizes_email()
    {
        var invitation = New("  Conjuge@Exemplo.com ");

        invitation.Email.ShouldBe("conjuge@exemplo.com");
        invitation.ExpiresAt.ShouldBe(Now.AddDays(7));
        invitation.IsPendingAt(Now.AddDays(7).AddSeconds(-1)).ShouldBeTrue();
        invitation.IsPendingAt(Now.AddDays(7)).ShouldBeFalse();
    }

    [Fact]
    public void Accept_requires_the_invited_email_and_is_single_use()
    {
        var invitation = New("conjuge@exemplo.com");
        var userId = Guid.CreateVersion7();

        invitation.Accept(userId, "outra@exemplo.com", Now).Error.ShouldBe(WorkspaceErrors.InvitationEmailMismatch);
        invitation.Accept(userId, "CONJUGE@exemplo.com", Now).IsSuccess.ShouldBeTrue();
        invitation.Accept(userId, "conjuge@exemplo.com", Now).Error.ShouldBe(WorkspaceErrors.InvitationNotPending);
        invitation.AcceptedByUserId.ShouldBe(userId);
    }

    [Fact]
    public void Expired_or_revoked_cannot_be_accepted()
    {
        var expired = New("a@exemplo.com");
        expired.Accept(Guid.CreateVersion7(), "a@exemplo.com", Now.AddDays(8)).Error.ShouldBe(WorkspaceErrors.InvitationExpired);

        var revoked = New("b@exemplo.com");
        revoked.Revoke(Now).IsSuccess.ShouldBeTrue();
        revoked.Accept(Guid.CreateVersion7(), "b@exemplo.com", Now).Error.ShouldBe(WorkspaceErrors.InvitationNotPending);
    }

    [Fact]
    public void Renew_replaces_token_and_extends_validity()
    {
        var invitation = New("a@exemplo.com");
        var newHash = Enumerable.Repeat((byte)7, 32).ToArray();

        invitation.Renew(newHash, Now.AddDays(10)).IsSuccess.ShouldBeTrue();

        invitation.TokenHash.ShouldBe(newHash);
        invitation.ExpiresAt.ShouldBe(Now.AddDays(17));
    }

    [Fact]
    public void Owner_role_cannot_be_invited() =>
        Invitation.Create(Guid.CreateVersion7(), "a@exemplo.com", WorkspaceRole.Owner, MemberRelationship.Adult, new byte[32], Guid.CreateVersion7(), Now)
            .Error.ShouldBe(WorkspaceErrors.OwnerRoleNotAssignable);

    private static Invitation New(string email) =>
        Invitation.Create(Guid.CreateVersion7(), email, WorkspaceRole.Member, MemberRelationship.Spouse, new byte[32], Guid.CreateVersion7(), Now).Value;
}

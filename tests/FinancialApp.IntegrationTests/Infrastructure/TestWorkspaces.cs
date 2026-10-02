using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Workspaces;

namespace FinancialApp.IntegrationTests.Infrastructure;

public static class TestWorkspaces
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Cria workspace (Owner = <paramref name="ownerId"/>), membros extras e uma assinatura em período gratuito
    /// (sem assinatura o app bloqueia o uso), gravando no tenant dele.
    /// </summary>
    public static async Task<Workspace> CreateAsync(
        PostgresFixture db,
        Guid ownerId,
        string name,
        WorkspaceType type = WorkspaceType.Family,
        params (Guid UserId, WorkspaceRole Role)[] members) =>
        await CreateAsync(db, ownerId, name, type, withSubscription: true, members);

    public static async Task<Workspace> CreateAsync(
        PostgresFixture db,
        Guid ownerId,
        string name,
        WorkspaceType type,
        bool withSubscription,
        params (Guid UserId, WorkspaceRole Role)[] members)
    {
        var workspace = Workspace.Create(name, type, ownerId, "Dono", Now).Value;
        foreach (var (userId, role) in members)
        {
            workspace.AddMember(userId, "Membro", role, MemberRelationship.Adult, Now);
        }

        await using var context = db.CreateContext(workspace.Id);
        context.Add(workspace);
        if (withSubscription)
        {
            context.Add(TrialFor(workspace.Id, ownerId));
        }

        await context.SaveChangesAsync();
        return workspace;
    }

    public static Subscription TrialFor(Guid workspaceId, Guid ownerId, DateTimeOffset? at = null) =>
        Subscription.StartTrial(
            workspaceId,
            ownerId,
            PaymentProvider.Fake,
            $"fake_cus_{ownerId:N}",
            $"fake_sub_{workspaceId:N}",
            StoredPaymentMethod.Create("fake_pm_4242", "Visa", "4242", 12, 2030),
            at ?? DateTimeOffset.UtcNow);
}

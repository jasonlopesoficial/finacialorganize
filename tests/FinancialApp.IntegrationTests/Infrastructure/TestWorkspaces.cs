using FinancialApp.Domain.Workspaces;

namespace FinancialApp.IntegrationTests.Infrastructure;

public static class TestWorkspaces
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Cria workspace (Owner = <paramref name="ownerId"/>) e, opcionalmente, membros extras, gravando no tenant dele.</summary>
    public static async Task<Workspace> CreateAsync(
        PostgresFixture db,
        Guid ownerId,
        string name,
        WorkspaceType type = WorkspaceType.Family,
        params (Guid UserId, WorkspaceRole Role)[] members)
    {
        var workspace = Workspace.Create(name, type, ownerId, "Dono", Now).Value;
        foreach (var (userId, role) in members)
        {
            workspace.AddMember(userId, "Membro", role, MemberRelationship.Adult, Now);
        }

        await using var context = db.CreateContext(workspace.Id);
        context.Add(workspace);
        await context.SaveChangesAsync();
        return workspace;
    }
}

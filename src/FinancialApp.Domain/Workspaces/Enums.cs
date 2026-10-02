namespace FinancialApp.Domain.Workspaces;

public enum WorkspaceType
{
    Individual = 1,
    Family = 2,
}

public enum WorkspaceStatus
{
    Active = 1,
    ReadOnly = 2,
    PendingDeletion = 3,
    Deleted = 4,
}

/// <summary>Papel de permissão no workspace (BR-MEM-001). Ordem crescente de privilégio não é usada para regras.</summary>
public enum WorkspaceRole
{
    Owner = 1,
    Admin = 2,
    Member = 3,
    Viewer = 4,
}

/// <summary>Rótulo de relacionamento familiar, independente do papel de permissão (BR-MEM-001).</summary>
public enum MemberRelationship
{
    Self = 1,
    Spouse = 2,
    Partner = 3,
    Adult = 4,
    Dependent = 5,
    Other = 6,
}

public enum MemberStatus
{
    Active = 1,
    Removed = 2,
}

public enum InvitationStatus
{
    Pending = 1,
    Accepted = 2,
    Declined = 3,
    Revoked = 4,
    Expired = 5,
}

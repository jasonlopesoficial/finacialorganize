using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Persistence.Configurations;

/// <summary>Schema <c>tenancy</c> (docs/09-database-design.md §5.2). Invariantes críticas também como constraints.</summary>
internal sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    public void Configure(EntityTypeBuilder<Workspace> builder)
    {
        builder.ToTable("workspaces", Schemas.Tenancy, t =>
        {
            t.HasCheckConstraint("ck_workspaces_name_length", "char_length(name) >= 2");
            t.HasCheckConstraint("ck_workspaces_type", "type IN ('Individual','Family')");
            t.HasCheckConstraint("ck_workspaces_status", "status IN ('Active','ReadOnly','PendingDeletion','Deleted')");
            t.HasCheckConstraint("ck_workspaces_currency", "currency = 'BRL'");
            t.HasCheckConstraint("ck_workspaces_deletion_requested", "status <> 'PendingDeletion' OR deletion_requested_at IS NOT NULL");
            t.HasCheckConstraint(
                "ck_workspaces_ownership_transfer_pair",
                "(pending_owner_member_id IS NULL) = (ownership_transfer_requested_at IS NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(Workspace.NameMaxLength);
        builder.Property(x => x.Type).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.TimeZoneId).HasMaxLength(64);
        builder.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(x => x.Locale).HasMaxLength(10);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.OwnerUserId);

        builder.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Members).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.ActiveMembers);
    }
}

internal sealed class WorkspaceMemberConfiguration : IEntityTypeConfiguration<WorkspaceMember>
{
    public void Configure(EntityTypeBuilder<WorkspaceMember> builder)
    {
        builder.ToTable("workspace_members", Schemas.Tenancy, t =>
        {
            t.HasCheckConstraint("ck_workspace_members_role", "role IN ('Owner','Admin','Member','Viewer')");
            t.HasCheckConstraint("ck_workspace_members_status", "status IN ('Active','Removed')");
            t.HasCheckConstraint("ck_workspace_members_login_for_privileged", "user_id IS NOT NULL OR role IN ('Member','Viewer')");
        });
        builder.HasKey(x => x.Id);

        // Principal das FKs compostas de responsável em lançamentos (ADR-006).
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.DisplayName).HasMaxLength(WorkspaceMember.DisplayNameMaxLength);
        builder.Property(x => x.Role).HasMaxLength(20);
        builder.Property(x => x.Relationship).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.WorkspaceId, x.UserId })
            .IsUnique()
            .HasFilter("status = 'Active' AND user_id IS NOT NULL")
            .HasDatabaseName("ux_workspace_members_active_user");
        builder.HasIndex(x => x.WorkspaceId)
            .IsUnique()
            .HasFilter("role = 'Owner' AND status = 'Active'")
            .HasDatabaseName("ux_workspace_members_single_owner");
        builder.HasIndex(x => x.UserId)
            .HasFilter("status = 'Active'")
            .HasDatabaseName("ix_workspace_members_user_active");
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable("invitations", Schemas.Tenancy, t =>
        {
            t.HasCheckConstraint("ck_invitations_role", "role IN ('Admin','Member','Viewer')");
            t.HasCheckConstraint("ck_invitations_status", "status IN ('Pending','Accepted','Declined','Revoked','Expired')");
            t.HasCheckConstraint("ck_invitations_token_hash_length", "octet_length(token_hash) = 32");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Email).HasMaxLength(254);
        builder.Property(x => x.Role).HasMaxLength(20);
        builder.Property(x => x.Relationship).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.InvitedByUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.TokenHash).IsUnique();
        builder.HasIndex(x => new { x.WorkspaceId, x.Email })
            .IsUnique()
            .HasFilter("status = 'Pending'")
            .HasDatabaseName("ux_invitations_pending_email");
        builder.HasIndex(x => new { x.Status, x.ExpiresAt })
            .HasFilter("status = 'Pending'")
            .HasDatabaseName("ix_invitations_pending_expiry");
    }
}

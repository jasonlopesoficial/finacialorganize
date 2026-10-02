using System.Net;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Auditing;

public enum AuditActorType
{
    User,
    PlatformAdmin,
    System,
    Webhook,
}

public enum AuditResult
{
    Success,
    Failure,
}

/// <summary>
/// Registro de auditoria append-only (docs/09-database-design.md, <c>audit.audit_logs</c>). Sem FKs para sobreviver
/// à exclusão de workspace/usuário. Nunca contém senhas, tokens ou dados de cartão.
/// </summary>
public sealed class AuditLog
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required DateTimeOffset OccurredAt { get; init; }

    public Guid? WorkspaceId { get; init; }

    public Guid? ActorUserId { get; init; }

    public required AuditActorType ActorType { get; init; }

    public required string Action { get; init; }

    public string? EntityType { get; init; }

    public Guid? EntityId { get; init; }

    /// <summary>JSON sanitizado.</summary>
    public string? Changes { get; init; }

    public required AuditResult Result { get; init; }

    public IPAddress? IpAddress { get; init; }

    public string? UserAgent { get; init; }

    public string? CorrelationId { get; init; }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("audit_logs", Schemas.Audit, t =>
        {
            t.HasCheckConstraint("ck_audit_logs_actor_type", "actor_type IN ('User','PlatformAdmin','System','Webhook')");
            t.HasCheckConstraint("ck_audit_logs_result", "result IN ('Success','Failure')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ActorType).HasMaxLength(20);
        builder.Property(x => x.Action).HasMaxLength(80);
        builder.Property(x => x.EntityType).HasMaxLength(60);
        builder.Property(x => x.Changes).HasColumnType("jsonb");
        builder.Property(x => x.Result).HasMaxLength(10);
        builder.Property(x => x.IpAddress).HasColumnType("inet");
        builder.Property(x => x.UserAgent).HasMaxLength(300);
        builder.Property(x => x.CorrelationId).HasMaxLength(64);
        builder.HasIndex(x => new { x.WorkspaceId, x.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(x => new { x.ActorUserId, x.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(x => new { x.Action, x.OccurredAt }).IsDescending(false, true);
    }
}

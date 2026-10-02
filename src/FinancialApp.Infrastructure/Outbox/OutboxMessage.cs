using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Outbox;

/// <summary>
/// Evento de domínio gravado na mesma transação da alteração (Transactional Outbox) e processado depois,
/// com retentativas. Garante que e-mails, notificações e integrações não se percam.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>Nome estável do tipo do evento (não o nome CLR, que pode mudar em refactors).</summary>
    public required string Type { get; init; }

    public required string Payload { get; init; }

    public Guid? WorkspaceId { get; init; }

    public string? CorrelationId { get; init; }

    public DateTimeOffset? ProcessedAt { get; set; }

    public short Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public string? LastError { get; set; }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages", Schemas.Infra);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Type).HasMaxLength(200);
        builder.Property(x => x.Payload).HasColumnType("jsonb");
        builder.Property(x => x.CorrelationId).HasMaxLength(64);
        builder.Property(x => x.LastError).HasMaxLength(2000);
        builder.Property(x => x.Attempts).HasDefaultValue((short)0);
        builder.HasIndex(x => x.NextAttemptAt)
            .HasDatabaseName("ix_outbox_messages_pending")
            .HasFilter("processed_at IS NULL");
    }
}

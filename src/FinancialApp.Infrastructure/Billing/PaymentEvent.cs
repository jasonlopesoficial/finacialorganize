using FinancialApp.Domain.Billing;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Billing;

public enum PaymentEventProcessing
{
    Pending = 1,
    Processed = 2,
    Ignored = 3,
}

/// <summary>
/// Inbox de webhooks (docs/13 §7): todo evento verificado é gravado uma única vez por (provedor, id externo) e
/// processado depois, de forma assíncrona e idempotente. Payload bruto fica aqui (não em logs).
/// </summary>
public sealed class PaymentEvent
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required PaymentProvider Provider { get; init; }

    public required string ExternalEventId { get; init; }

    public required string EventType { get; init; }

    public required string Payload { get; init; }

    public required DateTimeOffset ReceivedAt { get; init; }

    public PaymentEventProcessing ProcessingStatus { get; set; } = PaymentEventProcessing.Pending;

    public string? Outcome { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }
}

internal sealed class PaymentEventConfiguration : IEntityTypeConfiguration<PaymentEvent>
{
    public void Configure(EntityTypeBuilder<PaymentEvent> builder)
    {
        builder.ToTable("payment_events", Schemas.Billing);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Provider).HasMaxLength(20);
        builder.Property(x => x.ExternalEventId).HasMaxLength(200);
        builder.Property(x => x.EventType).HasMaxLength(60);
        builder.Property(x => x.Payload).HasColumnType("jsonb");
        builder.Property(x => x.ProcessingStatus).HasMaxLength(20);
        builder.Property(x => x.Outcome).HasMaxLength(500);
        builder.HasIndex(x => new { x.Provider, x.ExternalEventId }).IsUnique();
    }
}

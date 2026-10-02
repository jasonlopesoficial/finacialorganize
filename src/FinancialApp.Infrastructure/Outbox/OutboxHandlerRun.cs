using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Outbox;

/// <summary>Registro de que um handler já concluiu uma mensagem: evita reexecução em retentativas.</summary>
public sealed class OutboxHandlerRun
{
    public required Guid MessageId { get; init; }

    public required string Handler { get; init; }

    public required DateTimeOffset CompletedAt { get; init; }
}

internal sealed class OutboxHandlerRunConfiguration : IEntityTypeConfiguration<OutboxHandlerRun>
{
    public void Configure(EntityTypeBuilder<OutboxHandlerRun> builder)
    {
        builder.ToTable("outbox_handler_runs", Schemas.Infra);
        builder.HasKey(x => new { x.MessageId, x.Handler });
        builder.Property(x => x.Handler).HasMaxLength(300);
        builder.HasOne<OutboxMessage>().WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
    }
}

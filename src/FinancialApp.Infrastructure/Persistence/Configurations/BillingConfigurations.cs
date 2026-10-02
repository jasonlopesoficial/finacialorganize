using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Persistence.Configurations;

/// <summary>Schema <c>billing</c> (docs/13-subscription-billing.md §3). Nenhum dado de cartão além de bandeira, final e validade.</summary>
internal sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> builder)
    {
        builder.ToTable("subscriptions", Schemas.Billing, t =>
        {
            t.HasCheckConstraint("ck_subscriptions_status", "status IN ('Trialing','Active','PastDue','Suspended','Canceled','Expired')");
            t.HasCheckConstraint("ck_subscriptions_price_positive", "price_amount > 0");
            t.HasCheckConstraint("ck_subscriptions_trial_window", "trial_ends_at > trial_started_at");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Provider).HasMaxLength(20);
        builder.Property(x => x.ExternalCustomerId).HasMaxLength(100);
        builder.Property(x => x.ExternalSubscriptionId).HasMaxLength(100);
        builder.Property(x => x.Plan).HasMaxLength(40);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.ComplexProperty(x => x.Price, money =>
        {
            money.Property(m => m.Amount).HasColumnName("price_amount");
            money.Property(m => m.Currency).HasColumnName("price_currency").HasMaxLength(3).IsFixedLength();
        });
        builder.ComplexProperty(x => x.PaymentMethod, card =>
        {
            card.Property(c => c.ExternalId).HasColumnName("payment_method_external_id").HasMaxLength(100);
            card.Property(c => c.Brand).HasColumnName("payment_method_brand").HasMaxLength(30);
            card.Property(c => c.Last4).HasColumnName("payment_method_last4").HasMaxLength(4).IsFixedLength();
            card.Property(c => c.ExpMonth).HasColumnName("payment_method_exp_month");
            card.Property(c => c.ExpYear).HasColumnName("payment_method_exp_year");
        });

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.PayerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.History).WithOne().HasForeignKey(h => new { h.WorkspaceId, h.SubscriptionId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.History).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.Provider, x.ExternalSubscriptionId }).IsUnique();
        builder.HasIndex(x => x.WorkspaceId)
            .IsUnique()
            .HasFilter("status NOT IN ('Canceled','Expired')")
            .HasDatabaseName("ux_subscriptions_one_current_per_workspace");
        builder.HasIndex(x => x.PayerUserId);
        builder.HasIndex(x => new { x.Status, x.NextBillingAt });
    }
}

internal sealed class SubscriptionStatusChangeConfiguration : IEntityTypeConfiguration<SubscriptionStatusChange>
{
    public void Configure(EntityTypeBuilder<SubscriptionStatusChange> builder)
    {
        builder.ToTable("subscription_status_history", Schemas.Billing);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FromStatus).HasMaxLength(20);
        builder.Property(x => x.ToStatus).HasMaxLength(20);
        builder.Property(x => x.Trigger).HasMaxLength(60);
        builder.HasIndex(x => new { x.WorkspaceId, x.SubscriptionId, x.OccurredAt });
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", Schemas.Billing, t =>
            t.HasCheckConstraint("ck_payments_amount_positive", "amount > 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Provider).HasMaxLength(20);
        builder.Property(x => x.ExternalPaymentId).HasMaxLength(100);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.FailureCode).HasMaxLength(60);
        builder.ComplexProperty(x => x.Amount, money =>
        {
            money.Property(m => m.Amount).HasColumnName("amount");
            money.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
        });

        // FK composta (workspace_id, subscription_id): impede pagamento apontar para assinatura de outro workspace (ADR-006).
        builder.HasOne<Subscription>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.SubscriptionId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.Provider, x.ExternalPaymentId }).IsUnique();
        builder.HasIndex(x => new { x.WorkspaceId, x.SubscriptionId, x.AttemptedAt });
    }
}

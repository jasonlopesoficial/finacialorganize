using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Persistence.Configurations;

/// <summary>
/// Schema <c>cards</c> (docs/09 §5.5). Nenhum dado do plástico além do apelido e, opcionalmente, os 4 últimos
/// dígitos (BR-CARD-002). Nome único sem diferenciar maiúsculas: índice de expressão na migration.
/// </summary>
internal sealed class CreditCardConfiguration : IEntityTypeConfiguration<CreditCard>
{
    public void Configure(EntityTypeBuilder<CreditCard> builder)
    {
        builder.ToTable("credit_cards", Schemas.Cards, t =>
        {
            t.HasCheckConstraint("ck_credit_cards_brand", "brand IN ('Visa','Mastercard','Elo','Amex','Hipercard','Other')");
            t.HasCheckConstraint("ck_credit_cards_status", "status IN ('Active','Archived')");
            t.HasCheckConstraint("ck_credit_cards_limit", "credit_limit >= 0");
            t.HasCheckConstraint("ck_credit_cards_days", "closing_day BETWEEN 1 AND 31 AND due_day BETWEEN 1 AND 31");
            t.HasCheckConstraint("ck_credit_cards_last4", "last4 IS NULL OR last4 ~ '^[0-9]{4}$'");
            t.HasCheckConstraint("ck_credit_cards_color", "color ~ '^#[0-9A-F]{6}$'");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Name).HasMaxLength(CreditCard.NameMaxLength);
        builder.Property(x => x.Brand).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.Last4).HasMaxLength(4).IsFixedLength();
        builder.Property(x => x.Color).HasMaxLength(7).IsFixedLength();
        builder.Property(x => x.ClosingDay).HasColumnType("smallint");
        builder.Property(x => x.DueDay).HasColumnType("smallint");
        builder.ComplexProperty(x => x.CreditLimit, money =>
        {
            money.Property(m => m.Amount).HasColumnName("credit_limit");
            money.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
        });

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.PaymentAccountId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CreditCardInvoiceConfiguration : IEntityTypeConfiguration<CreditCardInvoice>
{
    public void Configure(EntityTypeBuilder<CreditCardInvoice> builder)
    {
        builder.ToTable("credit_card_invoices", Schemas.Cards, t =>
        {
            t.HasCheckConstraint("ck_credit_card_invoices_reference_month", "extract(day from reference_month) = 1");
            t.HasCheckConstraint("ck_credit_card_invoices_closing_after_start", "closing_date > period_start");
            t.HasCheckConstraint("ck_credit_card_invoices_due_after_closing", "due_date > closing_date");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.HasOne<CreditCard>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.CreditCardId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // BR-BILL-013: uma fatura por (cartão, mês de referência).
        builder.HasIndex(x => new { x.WorkspaceId, x.CreditCardId, x.ReferenceMonth }).IsUnique();
        builder.HasIndex(x => new { x.CreditCardId, x.ClosingDate });
    }
}

internal sealed class InstallmentPlanConfiguration : IEntityTypeConfiguration<InstallmentPlan>
{
    public void Configure(EntityTypeBuilder<InstallmentPlan> builder)
    {
        builder.ToTable("installment_plans", Schemas.Cards, t =>
        {
            t.HasCheckConstraint("ck_installment_plans_count", "installment_count BETWEEN 2 AND 72");
            t.HasCheckConstraint("ck_installment_plans_total", "total_amount > 0");
            t.HasCheckConstraint("ck_installment_plans_sum", "first_installment_amount + installment_amount * (installment_count - 1) = total_amount");
            t.HasCheckConstraint("ck_installment_plans_status", "status IN ('Active','Canceled')");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Description).HasMaxLength(FinancialApp.Domain.Transactions.Transaction.DescriptionMaxLength);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.EngineVersion).HasMaxLength(40);
        builder.Property(x => x.InstallmentCount).HasColumnType("smallint");
        builder.ComplexProperty(x => x.TotalAmount, m => m.Property(p => p.Amount).HasColumnName("total_amount"));
        builder.ComplexProperty(x => x.FirstInstallmentAmount, m => m.Property(p => p.Amount).HasColumnName("first_installment_amount"));
        builder.ComplexProperty(x => x.InstallmentAmount, m => m.Property(p => p.Amount).HasColumnName("installment_amount"));
        builder.ComplexProperty(x => x.TotalAmount, m => m.Property(p => p.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength());
        builder.ComplexProperty(x => x.FirstInstallmentAmount, m => m.Property(p => p.Currency).HasColumnName("first_installment_currency").HasMaxLength(3).IsFixedLength());
        builder.ComplexProperty(x => x.InstallmentAmount, m => m.Property(p => p.Currency).HasColumnName("installment_currency").HasMaxLength(3).IsFixedLength());

        builder.HasOne<CreditCard>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.CreditCardId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Category>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.CategoryId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

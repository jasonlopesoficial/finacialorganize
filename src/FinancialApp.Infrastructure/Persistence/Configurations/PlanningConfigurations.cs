using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Persistence.Configurations;

/// <summary><c>planning.recurring_transactions</c> (docs/09 §5.6). Transferências recorrentes ficam para a V1.</summary>
internal sealed class RecurringTransactionConfiguration : IEntityTypeConfiguration<RecurringTransaction>
{
    public void Configure(EntityTypeBuilder<RecurringTransaction> builder)
    {
        builder.ToTable("recurring_transactions", Schemas.Planning, t =>
        {
            t.HasCheckConstraint("ck_recurring_type", "type IN ('Income','Expense')");
            t.HasCheckConstraint("ck_recurring_amount", "amount > 0");
            t.HasCheckConstraint("ck_recurring_source", "(account_id IS NULL) <> (credit_card_id IS NULL)");
            t.HasCheckConstraint("ck_recurring_frequency", "frequency IN ('Weekly','Monthly','Quarterly','Yearly','Custom')");
            t.HasCheckConstraint("ck_recurring_interval", "interval BETWEEN 1 AND 365");
            t.HasCheckConstraint("ck_recurring_custom_unit", "(frequency = 'Custom') = (custom_unit IS NOT NULL)");
            t.HasCheckConstraint("ck_recurring_end", "end_date IS NULL OR end_date >= start_date - 1");
            t.HasCheckConstraint("ck_recurring_end_xor_count", "end_date IS NULL OR max_occurrences IS NULL");
            t.HasCheckConstraint("ck_recurring_max", "max_occurrences IS NULL OR max_occurrences > 0");
            t.HasCheckConstraint("ck_recurring_status", "status IN ('Active','Paused','Ended')");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Type).HasMaxLength(20);
        builder.Property(x => x.Description).HasMaxLength(FinancialApp.Domain.Transactions.Transaction.DescriptionMaxLength);
        builder.Property(x => x.Frequency).HasMaxLength(10);
        builder.Property(x => x.CustomUnit).HasMaxLength(10);
        builder.Property(x => x.Status).HasMaxLength(10);
        builder.Property(x => x.Interval).HasColumnType("smallint");
        builder.Property(x => x.MaxOccurrences).HasColumnType("smallint");
        builder.ComplexProperty(x => x.Amount, money =>
        {
            money.Property(m => m.Amount).HasColumnName("amount");
            money.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
        });

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Category>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.CategoryId }).HasPrincipalKey(c => new { c.WorkspaceId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.AccountId }).HasPrincipalKey(a => new { a.WorkspaceId, a.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CreditCard>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.CreditCardId }).HasPrincipalKey(c => new { c.WorkspaceId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkspaceMember>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ResponsibleMemberId }).HasPrincipalKey(m => new { m.WorkspaceId, m.Id }).OnDelete(DeleteBehavior.Restrict);

        // Job de materialização.
        builder.HasIndex(x => new { x.Status, x.MaterializedUntil }).HasFilter("status = 'Active' AND NOT is_deleted");
    }
}

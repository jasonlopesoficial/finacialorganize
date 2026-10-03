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

/// <summary><c>planning.budgets</c> e itens (docs/09 §5.6): um orçamento por mês; um item por categoria.</summary>
internal sealed class BudgetConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Budgets.Budget>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Budgets.Budget> builder)
    {
        builder.ToTable("budgets", Schemas.Planning, t => t.HasCheckConstraint("ck_budgets_month", "extract(day from month) = 1"));
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Items).WithOne()
            .HasForeignKey(i => new { i.WorkspaceId, i.BudgetId })
            .HasPrincipalKey(b => new { b.WorkspaceId, b.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(x => new { x.WorkspaceId, x.Month }).IsUnique().HasFilter("NOT is_deleted");
    }
}

internal sealed class BudgetItemConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Budgets.BudgetItem>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Budgets.BudgetItem> builder)
    {
        builder.ToTable("budget_items", Schemas.Planning, t => t.HasCheckConstraint("ck_budget_items_planned", "planned_amount > 0"));
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.ComplexProperty(x => x.Planned, money =>
        {
            money.Property(m => m.Amount).HasColumnName("planned_amount");
            money.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
        });
        builder.HasOne<Category>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.CategoryId }).HasPrincipalKey(c => new { c.WorkspaceId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.BudgetId, x.CategoryId }).IsUnique();
    }
}

/// <summary><c>planning.budget_alerts</c>: um registro por (item, limiar) — BR-BUD-006.</summary>
internal sealed class BudgetAlertConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Budgets.BudgetAlert>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Budgets.BudgetAlert> builder)
    {
        builder.ToTable("budget_alerts", Schemas.Planning, t => t.HasCheckConstraint("ck_budget_alerts_threshold", "threshold IN (70,80,90,100)"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Threshold).HasColumnType("smallint");
        builder.ComplexProperty(x => x.Actual, money =>
        {
            money.Property(m => m.Amount).HasColumnName("actual_amount");
            money.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
        });
        builder.HasOne<FinancialApp.Domain.Budgets.BudgetItem>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.BudgetItemId })
            .HasPrincipalKey(i => new { i.WorkspaceId, i.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.BudgetItemId, x.Threshold }).IsUnique();
    }
}

/// <summary>
/// <c>notifications.notifications</c> (docs/09 §5.10): do usuário, não do workspace (sem filtro de tenant; toda
/// consulta filtra pelo usuário logado). <c>UNIQUE (user_id, dedup_key)</c>.
/// </summary>
internal sealed class NotificationConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Notifications.Notification>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Notifications.Notification> builder)
    {
        builder.ToTable("notifications", Schemas.Notifications, t => t.HasCheckConstraint("ck_notifications_severity", "severity IN ('Info','Low','Medium','High')"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Type).HasMaxLength(60);
        builder.Property(x => x.Severity).HasMaxLength(10);
        builder.Property(x => x.Title).HasMaxLength(FinancialApp.Domain.Notifications.Notification.TitleMaxLength);
        builder.Property(x => x.Body).HasMaxLength(FinancialApp.Domain.Notifications.Notification.BodyMaxLength);
        builder.Property(x => x.Link).HasMaxLength(300);
        builder.Property(x => x.DedupKey).HasMaxLength(200);
        builder.HasOne<FinancialApp.Infrastructure.Identity.ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.UserId, x.DedupKey }).IsUnique();
        builder.HasIndex(x => new { x.UserId, x.ReadAt, x.CreatedAt });
    }
}

/// <summary>Escolhas do checklist de primeiro acesso: uma linha por workspace.</summary>
internal sealed class OnboardingChecklistConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Onboarding.OnboardingChecklist>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Onboarding.OnboardingChecklist> builder)
    {
        builder.ToTable("onboarding_checklists", Schemas.Planning);
        builder.HasKey(x => x.Id);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.WorkspaceId).IsUnique();
    }
}

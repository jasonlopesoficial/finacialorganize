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
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id }).HasName("ak_recurring_transactions_workspace_id_id");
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

/// <summary><c>notifications.notification_preferences</c>: um registro por (usuário, tipo, canal).</summary>
internal sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Notifications.NotificationPreference>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Notifications.NotificationPreference> builder)
    {
        builder.ToTable("notification_preferences", Schemas.Notifications, t => t.HasCheckConstraint("ck_notification_preferences_channel", "channel IN ('InApp','Email')"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.NotificationType).HasMaxLength(FinancialApp.Domain.Notifications.NotificationPreference.TypeMaxLength);
        builder.Property(x => x.Channel).HasMaxLength(10);
        builder.HasOne<FinancialApp.Infrastructure.Identity.ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.UserId, x.NotificationType, x.Channel }).IsUnique();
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

/// <summary><c>debts.debts</c> (docs/09 §5.7). Pagamentos e histórico de saldo são filhos com FK composta.</summary>
internal sealed class DebtConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Debts.Debt>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Debts.Debt> builder)
    {
        builder.ToTable("debts", Schemas.Debts, t =>
        {
            t.HasCheckConstraint("ck_debts_balance", "current_balance >= 0");
            t.HasCheckConstraint("ck_debts_rate", "interest_rate IS NULL OR (interest_rate >= 0 AND interest_rate <= 10)");
            t.HasCheckConstraint("ck_debts_rate_period", "(interest_rate IS NULL) = (interest_rate_period IS NULL)");
            t.HasCheckConstraint("ck_debts_cet_period", "(cet_rate IS NULL) = (cet_period IS NULL)");
            t.HasCheckConstraint("ck_debts_installments", "remaining_installments IS NULL OR total_installments IS NULL OR remaining_installments <= total_installments");
            t.HasCheckConstraint("ck_debts_installment_amount", "installment_amount IS NULL OR installment_amount > 0");
            t.HasCheckConstraint("ck_debts_minimum", "minimum_payment IS NULL OR minimum_payment >= 0");
            t.HasCheckConstraint("ck_debts_due_day", "due_day IS NULL OR due_day BETWEEN 1 AND 31");
            t.HasCheckConstraint("ck_debts_status", "status IN ('Active','PaidOff')");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Creditor).HasMaxLength(FinancialApp.Domain.Debts.Debt.CreditorMaxLength);
        builder.Property(x => x.Notes).HasMaxLength(FinancialApp.Domain.Debts.Debt.NotesMaxLength);
        builder.Property(x => x.Type).HasMaxLength(30);
        builder.Property(x => x.Amortization).HasMaxLength(10);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.InterestRatePeriod).HasMaxLength(10);
        builder.Property(x => x.CetPeriod).HasMaxLength(10);
        builder.Property(x => x.InterestRate).HasColumnType("numeric(12,8)");
        builder.Property(x => x.CetRate).HasColumnType("numeric(12,8)");
        builder.Property(x => x.TotalInstallments).HasColumnType("smallint");
        builder.Property(x => x.RemainingInstallments).HasColumnType("smallint");
        builder.Property(x => x.DueDay).HasColumnType("smallint");
        builder.ComplexProperty(x => x.CurrentBalance, money =>
        {
            money.Property(m => m.Amount).HasColumnName("current_balance");
            money.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
        });
        builder.Ignore(x => x.Rate);
        builder.Ignore(x => x.Cet);
        builder.Ignore(x => x.MonthlyRate);
        builder.Ignore(x => x.MonthlyPayment);
        builder.Ignore(x => x.HasIncompleteData);
        builder.Ignore(x => x.NextDueDate);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.PaymentAccountId }).HasPrincipalKey(a => new { a.WorkspaceId, a.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RecurringTransaction>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.LinkedRecurringTransactionId }).HasPrincipalKey(r => new { r.WorkspaceId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Payments).WithOne()
            .HasForeignKey(p => new { p.WorkspaceId, p.DebtId })
            .HasPrincipalKey(d => new { d.WorkspaceId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.BalanceHistory).WithOne()
            .HasForeignKey(h => new { h.WorkspaceId, h.DebtId })
            .HasPrincipalKey(d => new { d.WorkspaceId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(x => x.BalanceHistory).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(x => new { x.WorkspaceId, x.Status }).HasFilter("NOT is_deleted");
    }
}

/// <summary><c>debts.debt_plans</c> (docs/09): um plano ativo por workspace; resultado congelado em <c>jsonb</c>.</summary>
internal sealed class DebtPlanConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Debts.DebtPlan>
{
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Debts.DebtPlan> builder)
    {
        builder.ToTable("debt_plans", Schemas.Debts, t =>
        {
            t.HasCheckConstraint("ck_debt_plans_budget", "monthly_budget > 0");
            t.HasCheckConstraint("ck_debt_plans_lump_sum", "lump_sum_amount IS NULL OR lump_sum_amount > 0");
            t.HasCheckConstraint("ck_debt_plans_strategy", "strategy IN ('Avalanche','Snowball','CashFlowRelease','Custom')");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Name).HasMaxLength(FinancialApp.Domain.Debts.DebtPlan.NameMaxLength);
        builder.Property(x => x.Strategy).HasMaxLength(20);
        builder.Property(x => x.EngineVersion).HasMaxLength(40);
        builder.Property(x => x.Summary)
            .HasColumnType("jsonb")
            .HasConversion(
                v => System.Text.Json.JsonSerializer.Serialize(v, Json),
                v => System.Text.Json.JsonSerializer.Deserialize<FinancialApp.Domain.Debts.DebtPlanSummary>(v, Json)!,
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<FinancialApp.Domain.Debts.DebtPlanSummary>(
                    (a, b) => System.Text.Json.JsonSerializer.Serialize(a, Json) == System.Text.Json.JsonSerializer.Serialize(b, Json),
                    v => System.Text.Json.JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
                    v => v));
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.WorkspaceId).IsUnique().HasFilter("is_active AND NOT is_deleted").HasDatabaseName("ux_debt_plans_active");
    }
}

internal sealed class DebtPaymentConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Debts.DebtPayment>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Debts.DebtPayment> builder)
    {
        builder.ToTable("debt_payments", Schemas.Debts, t =>
        {
            t.HasCheckConstraint("ck_debt_payments_amount", "amount > 0");
            t.HasCheckConstraint("ck_debt_payments_split", "principal IS NULL OR principal + coalesce(interest, 0) = amount");
            t.HasCheckConstraint("ck_debt_payments_kind", "kind IN ('Regular','Extra','Settlement')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(20);
        builder.HasOne<FinancialApp.Domain.Transactions.Transaction>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.TransactionId })
            .HasPrincipalKey(t => new { t.WorkspaceId, t.Id })
            .OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class DebtBalanceRecordConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Debts.DebtBalanceRecord>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Debts.DebtBalanceRecord> builder)
    {
        builder.ToTable("debt_balance_history", Schemas.Debts, t => t.HasCheckConstraint("ck_debt_balance_history_balance", "balance >= 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Source).HasMaxLength(20);
    }
}

/// <summary><c>planning.goals</c> (docs/09, BR-GOAL-001..006): uma meta de reserva de emergência ativa por workspace.</summary>
internal sealed class GoalConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Goals.Goal>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Goals.Goal> builder)
    {
        builder.ToTable("goals", Schemas.Planning, t =>
        {
            t.HasCheckConstraint("ck_goals_target", "target_amount > 0");
            t.HasCheckConstraint("ck_goals_initial", "initial_amount >= 0");
            t.HasCheckConstraint("ck_goals_planned", "planned_monthly_contribution IS NULL OR planned_monthly_contribution > 0");
            t.HasCheckConstraint("ck_goals_type", "type IN ('EmergencyFund','Travel','Vehicle','Home','Education','Wedding','Retirement','Other')");
            t.HasCheckConstraint("ck_goals_status", "status IN ('Active','Paused','Achieved','Canceled')");
            t.HasCheckConstraint("ck_goals_reserve_months", "reserve_months IS NULL OR (type = 'EmergencyFund' AND reserve_months IN (3, 6, 9, 12))");
            t.HasCheckConstraint("ck_goals_manual_essential", "manual_essential_monthly IS NULL OR manual_essential_monthly > 0");
        });
        builder.Property(x => x.ReserveMonths).HasColumnType("smallint");
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Name).HasMaxLength(FinancialApp.Domain.Goals.Goal.NameMaxLength);
        builder.Property(x => x.Notes).HasMaxLength(FinancialApp.Domain.Goals.Goal.NotesMaxLength);
        builder.Property(x => x.Type).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Ignore(x => x.ManualAmount);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.LinkedAccountId }).HasPrincipalKey(a => new { a.WorkspaceId, a.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Contributions).WithOne()
            .HasForeignKey(c => new { c.WorkspaceId, c.GoalId })
            .HasPrincipalKey(g => new { g.WorkspaceId, g.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Contributions).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(x => new { x.WorkspaceId, x.Status }).HasFilter("NOT is_deleted");
        builder.HasIndex(x => x.WorkspaceId).IsUnique().HasFilter("type = 'EmergencyFund' AND status = 'Active' AND NOT is_deleted").HasDatabaseName("ux_goals_active_emergency_fund");
    }
}

internal sealed class GoalContributionConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Goals.GoalContribution>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Goals.GoalContribution> builder)
    {
        builder.ToTable("goal_contributions", Schemas.Planning, t =>
        {
            t.HasCheckConstraint("ck_goal_contributions_amount", "amount > 0");
            t.HasCheckConstraint("ck_goal_contributions_kind", "kind IN ('Deposit','Withdrawal')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(20);
        builder.Property(x => x.Notes).HasMaxLength(FinancialApp.Domain.Goals.GoalContribution.NotesMaxLength);
    }
}

/// <summary><c>wealth.assets</c> e avaliações (docs/09 §5.8, BR-NW-005).</summary>
internal sealed class AssetConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Wealth.Asset>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Wealth.Asset> builder)
    {
        builder.ToTable("assets", Schemas.Wealth, t =>
        {
            t.HasCheckConstraint("ck_assets_value", "current_value >= 0");
            t.HasCheckConstraint("ck_assets_type", "type IN ('Investment','RealEstate','Vehicle','Cash','Other')");
            t.HasCheckConstraint("ck_assets_status", "status IN ('Active','Sold','Archived')");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Name).HasMaxLength(FinancialApp.Domain.Wealth.Asset.NameMaxLength);
        builder.Property(x => x.Notes).HasMaxLength(FinancialApp.Domain.Wealth.Asset.NotesMaxLength);
        builder.Property(x => x.Type).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Valuations).WithOne()
            .HasForeignKey(v => new { v.WorkspaceId, v.AssetId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Valuations).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(x => new { x.WorkspaceId, x.Status }).HasFilter("NOT is_deleted");
    }
}

internal sealed class AssetValuationConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Wealth.AssetValuation>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Wealth.AssetValuation> builder)
    {
        builder.ToTable("asset_valuations", Schemas.Wealth, t => t.HasCheckConstraint("ck_asset_valuations_value", "value >= 0"));
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.AssetId, x.ValuationDate }).IsUnique();
    }
}

internal sealed class LiabilityConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Wealth.Liability>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Wealth.Liability> builder)
    {
        builder.ToTable("liabilities", Schemas.Wealth, t =>
        {
            t.HasCheckConstraint("ck_liabilities_balance", "current_balance >= 0");
            t.HasCheckConstraint("ck_liabilities_status", "status IN ('Active','Sold','Archived')");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Name).HasMaxLength(FinancialApp.Domain.Wealth.Liability.NameMaxLength);
        builder.Property(x => x.Notes).HasMaxLength(FinancialApp.Domain.Wealth.Liability.NotesMaxLength);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary><c>intelligence.financial_insights</c> (docs/09): um por chave de deduplicação.</summary>
internal sealed class FinancialInsightConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Insights.FinancialInsight>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Insights.FinancialInsight> builder)
    {
        builder.ToTable("financial_insights", Schemas.Intelligence, t =>
        {
            t.HasCheckConstraint("ck_financial_insights_severity", "severity IN ('Critical','Attention','Info','Positive')");
            t.HasCheckConstraint("ck_financial_insights_status", "status IN ('New','Seen','Dismissed','Expired')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Code).HasMaxLength(FinancialApp.Domain.Insights.FinancialInsight.CodeMaxLength);
        builder.Property(x => x.Subject).HasMaxLength(FinancialApp.Domain.Insights.FinancialInsight.SubjectMaxLength);
        builder.Property(x => x.Period).HasMaxLength(20);
        builder.Property(x => x.DedupKey).HasMaxLength(FinancialApp.Domain.Insights.FinancialInsight.DedupMaxLength);
        builder.Property(x => x.Severity).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.Title).HasMaxLength(200);
        builder.Property(x => x.Message).HasMaxLength(1000);
        builder.Property(x => x.Link).HasMaxLength(100);
        builder.Property(x => x.Parameters).HasColumnType("jsonb");
        builder.Property(x => x.EngineVersion).HasMaxLength(40);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.WorkspaceId, x.DedupKey }).IsUnique();
        builder.HasIndex(x => new { x.WorkspaceId, x.Status, x.GeneratedAt });
    }
}

/// <summary><c>tenancy.onboarding_profiles</c> (docs/09): um perfil por workspace; listas em <c>text[]</c>.</summary>
internal sealed class OnboardingProfileConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Onboarding.OnboardingProfile>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Onboarding.OnboardingProfile> builder)
    {
        builder.ToTable("onboarding_profiles", Schemas.Tenancy, t =>
        {
            t.HasCheckConstraint("ck_onboarding_income", "declared_monthly_income IS NULL OR declared_monthly_income >= 0");
            t.HasCheckConstraint("ck_onboarding_income_day", "usual_income_day IS NULL OR usual_income_day BETWEEN 1 AND 31");
            t.HasCheckConstraint("ck_onboarding_dependents", "dependents_count IS NULL OR dependents_count >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.CurrentStep).HasMaxLength(20);
        builder.Property(x => x.IncomeType).HasMaxLength(10);
        builder.Property(x => x.UsualIncomeDay).HasColumnType("smallint");
        builder.Property(x => x.DependentsCount).HasColumnType("smallint");
        builder.Property(x => x.Version).HasColumnType("smallint");
        builder.Ignore(x => x.CompletedSteps);
        builder.Ignore(x => x.Goals);
        builder.PrimitiveCollection<List<string>>("_completedSteps").HasColumnName("completed_steps");
        builder.PrimitiveCollection<List<string>>("_goals").HasColumnName("goals");
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<RecurringTransaction>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.IncomeRecurringTransactionId }).HasPrincipalKey(r => new { r.WorkspaceId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.WorkspaceId).IsUnique();
    }
}

/// <summary><c>wealth.financial_snapshots</c>: um por (workspace, data, tipo).</summary>
internal sealed class FinancialSnapshotConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Onboarding.FinancialSnapshot>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Onboarding.FinancialSnapshot> builder)
    {
        builder.ToTable("financial_snapshots", Schemas.Wealth, t => t.HasCheckConstraint("ck_financial_snapshots_kind", "kind IN ('Onboarding','Manual','Monthly')"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(20);
        builder.Property(x => x.Metrics).HasColumnType("jsonb");
        builder.Property(x => x.EngineVersion).HasMaxLength(40);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // Histórico: cada atualização é um registro (sem unicidade por dia); consultas pelo mais recente.
        builder.HasIndex(x => new { x.WorkspaceId, x.CreatedAt });
        // Fechamento mensal: no máximo um por mês (o job é idempotente e a corrida entre instâncias falha aqui).
        builder.HasIndex(x => new { x.WorkspaceId, x.SnapshotDate }).IsUnique().HasFilter("kind = 'Monthly'").HasDatabaseName("ux_financial_snapshots_monthly");
    }
}

/// <summary><c>integrations.import_batches</c> e linhas (docs/09). O arquivo em si não é guardado.</summary>
internal sealed class ImportBatchConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Imports.ImportBatch>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Imports.ImportBatch> builder)
    {
        builder.ToTable("import_batches", Schemas.Integrations, t => t.HasCheckConstraint("ck_import_batches_status", "status IN ('Mapping','Reviewing','Completed','Canceled','Undone')"));
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.FileName).HasMaxLength(FinancialApp.Domain.Imports.ImportBatch.FileNameMaxLength);
        builder.Property(x => x.Format).HasMaxLength(10);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.FileSha256).HasMaxLength(64);
        builder.Property(x => x.CsvData).HasColumnType("jsonb");
        builder.Property(x => x.ColumnMapping).HasColumnType("jsonb");
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.AccountId }).HasPrincipalKey(a => new { a.WorkspaceId, a.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Rows).WithOne()
            .HasForeignKey(r => new { r.WorkspaceId, r.BatchId })
            .HasPrincipalKey(b => new { b.WorkspaceId, b.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Rows).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(x => new { x.WorkspaceId, x.AccountId, x.FileSha256 });
    }
}

internal sealed class ImportRowConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Imports.ImportRow>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Imports.ImportRow> builder)
    {
        builder.ToTable("import_rows", Schemas.Integrations);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Description).HasMaxLength(FinancialApp.Domain.Imports.ImportRow.DescriptionMaxLength);
        builder.Property(x => x.Merchant).HasMaxLength(FinancialApp.Domain.Imports.ImportRow.DescriptionMaxLength);
        builder.Property(x => x.ExternalId).HasMaxLength(FinancialApp.Domain.Transactions.Transaction.ExternalIdMaxLength);
        builder.Property(x => x.SuggestionSource).HasMaxLength(20);
        builder.Property(x => x.SuggestionReason).HasMaxLength(200);
        builder.Property(x => x.Duplicate).HasMaxLength(20);
        builder.Property(x => x.Decision).HasMaxLength(10);
        builder.Ignore(x => x.IsValid);
        builder.Ignore(x => x.IsExpense);
        builder.HasIndex(x => new { x.BatchId, x.RowNumber }).IsUnique();
    }
}

/// <summary><c>integrations.categorization_rules</c>: uma regra por (tipo, texto, despesa ou receita).</summary>
internal sealed class CategorizationRuleConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Imports.CategorizationRule>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Imports.CategorizationRule> builder)
    {
        builder.ToTable("categorization_rules", Schemas.Integrations);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.MatchType).HasMaxLength(20);
        builder.Property(x => x.Pattern).HasMaxLength(FinancialApp.Domain.Imports.CategorizationRule.PatternMaxLength);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Category>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.CategoryId }).HasPrincipalKey(c => new { c.WorkspaceId, c.Id }).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.WorkspaceId, x.MatchType, x.Pattern, x.IsExpense }).IsUnique();
    }
}

using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Persistence.Configurations;

/// <summary>
/// Schema <c>ledger</c> (docs/09-database-design.md §5.4). Nome único por workspace sem diferenciar maiúsculas
/// (<c>lower(name)</c>, só contas não excluídas): índice de expressão criado na migration <c>Accounts</c>.
/// </summary>
internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts", Schemas.Ledger, t =>
        {
            t.HasCheckConstraint("ck_accounts_type", "type IN ('Checking','Savings','Wallet','Digital','Investment','Cash','Other')");
            t.HasCheckConstraint("ck_accounts_status", "status IN ('Active','Archived')");
            t.HasCheckConstraint("ck_accounts_color", "color ~ '^#[0-9A-F]{6}$'");
            t.HasCheckConstraint("ck_accounts_name_length", "char_length(name) >= 1");
            t.HasCheckConstraint("ck_accounts_currency", "initial_balance_currency = 'BRL'");
        });
        builder.HasKey(x => x.Id);

        // Principal das FKs compostas (workspace_id, account_id) de transações, cartões e metas (ADR-006).
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });

        builder.Property(x => x.Name).HasMaxLength(Account.NameMaxLength);
        builder.Property(x => x.Type).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.Color).HasMaxLength(7).IsFixedLength();
        builder.Property(x => x.Icon).HasMaxLength(Account.IconMaxLength);
        builder.ComplexProperty(x => x.InitialBalance, money =>
        {
            money.Property(m => m.Amount).HasColumnName("initial_balance");
            money.Property(m => m.Currency).HasColumnName("initial_balance_currency").HasMaxLength(3).IsFixedLength();
        });

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.WorkspaceId, x.Status, x.SortOrder });
    }
}

/// <summary>
/// <c>ledger.categories</c> (docs/09 §5.4). Hierarquia por FK composta (workspace_id, parent_id): a mãe nunca é de
/// outro workspace. Nome único por (workspace, mãe, tipo) entre não arquivadas: índice de expressão na migration.
/// </summary>
internal sealed class CategoryConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Categories.Category>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Categories.Category> builder)
    {
        builder.ToTable("categories", Schemas.Ledger, t =>
        {
            t.HasCheckConstraint("ck_categories_kind", "kind IN ('Income','Expense')");
            t.HasCheckConstraint("ck_categories_expense_class", "(kind = 'Expense') = (expense_class IS NOT NULL)");
            t.HasCheckConstraint("ck_categories_expense_class_values", "expense_class IS NULL OR expense_class IN ('Essential','Discretionary','DebtService','SavingsInvestment','Other')");
            t.HasCheckConstraint("ck_categories_color", "color ~ '^#[0-9A-F]{6}$'");
            t.HasCheckConstraint("ck_categories_not_own_parent", "parent_id IS NULL OR parent_id <> id");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });

        builder.Property(x => x.Name).HasMaxLength(FinancialApp.Domain.Categories.Category.NameMaxLength);
        builder.Property(x => x.Kind).HasMaxLength(10);
        builder.Property(x => x.ExpenseClass).HasMaxLength(20);
        builder.Property(x => x.SystemKey).HasMaxLength(100);
        builder.Property(x => x.Color).HasMaxLength(7).IsFixedLength();
        builder.Property(x => x.Icon).HasMaxLength(FinancialApp.Domain.Categories.Category.IconMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialApp.Domain.Categories.Category>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ParentId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.WorkspaceId, x.Kind, x.Archived });
        builder.HasIndex(x => new { x.WorkspaceId, x.SystemKey }).IsUnique().HasFilter("system_key IS NOT NULL");
    }
}

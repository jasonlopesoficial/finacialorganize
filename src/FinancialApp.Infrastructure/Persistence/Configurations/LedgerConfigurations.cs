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

        // Nome explícito: configurações que referenciam categorias podem rodar antes desta (ordem alfabética) e o
        // nome gerado sairia da entidade, não da tabela.
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id }).HasName("ak_categories_workspace_id_id");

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

/// <summary>
/// <c>ledger.transactions</c> (docs/09 §5.4). FKs compostas (workspace_id, …) para conta, categoria e responsável:
/// o banco impede apontar para dados de outro workspace. Colunas de cartão, parcelamento e recorrência entram nas
/// migrations das Fases F7/F8.
/// </summary>
internal sealed class TransactionConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Transactions.Transaction>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Transactions.Transaction> builder)
    {
        builder.ToTable("transactions", Schemas.Ledger, t =>
        {
            t.HasCheckConstraint("ck_transactions_type", "type IN ('Income','Expense','Transfer','CardPayment','Refund')");
            t.HasCheckConstraint("ck_transactions_status", "status IN ('Pending','Paid','Canceled')");
            t.HasCheckConstraint("ck_transactions_source", "source IN ('Manual','Recurring','Installment','Import','OpenFinance','System')");
            t.HasCheckConstraint("ck_transactions_amount_positive", "amount > 0");
            t.HasCheckConstraint("ck_transactions_currency", "currency = 'BRL'");
            t.HasCheckConstraint("ck_transactions_description", "char_length(description) >= 1");

            // BR-TXN-003: de onde sai o dinheiro, por tipo.
            t.HasCheckConstraint(
                "ck_transactions_shape",
                "(type = 'Income' AND account_id IS NOT NULL AND credit_card_id IS NULL AND transfer_group_id IS NULL) OR " +
                "(type IN ('Expense','Refund') AND ((account_id IS NOT NULL) <> (credit_card_id IS NOT NULL)) AND transfer_group_id IS NULL) OR " +
                "(type = 'Transfer' AND account_id IS NOT NULL AND credit_card_id IS NULL AND category_id IS NULL AND transfer_group_id IS NOT NULL AND transfer_direction IN ('Out','In')) OR " +
                "(type = 'CardPayment' AND account_id IS NOT NULL AND credit_card_id IS NOT NULL AND credit_card_invoice_id IS NOT NULL AND category_id IS NULL)");
            t.HasCheckConstraint("ck_transactions_card_has_invoice", "credit_card_id IS NULL OR credit_card_invoice_id IS NOT NULL");
            t.HasCheckConstraint("ck_transactions_installment_pair", "(installment_plan_id IS NULL) = (installment_number IS NULL)");
            t.HasCheckConstraint("ck_transactions_installment_number", "installment_number IS NULL OR installment_number >= 1");
            t.HasCheckConstraint("ck_transactions_recurrence_pair", "(recurring_transaction_id IS NULL) = (occurrence_date IS NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id }).HasName("ak_transactions_workspace_id_id");

        builder.Property(x => x.Type).HasMaxLength(20);
        builder.Property(x => x.Status).HasMaxLength(10);
        builder.Property(x => x.Source).HasMaxLength(20);
        builder.Property(x => x.TransferDirection).HasMaxLength(3);
        builder.Property(x => x.Description).HasMaxLength(FinancialApp.Domain.Transactions.Transaction.DescriptionMaxLength);
        builder.Property(x => x.DescriptionNormalized).HasMaxLength(FinancialApp.Domain.Transactions.Transaction.DescriptionMaxLength);
        builder.Property(x => x.Notes).HasMaxLength(FinancialApp.Domain.Transactions.Transaction.NotesMaxLength);
        builder.ComplexProperty(x => x.Amount, money =>
        {
            money.Property(m => m.Amount).HasColumnName("amount");
            money.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
        });

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.AccountId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialApp.Domain.Categories.Category>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.CategoryId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkspaceMember>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ResponsibleMemberId })
            .HasPrincipalKey(m => new { m.WorkspaceId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FinancialApp.Domain.CreditCards.CreditCard>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.CreditCardId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialApp.Domain.CreditCards.CreditCardInvoice>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.CreditCardInvoiceId })
            .HasPrincipalKey(i => new { i.WorkspaceId, i.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialApp.Domain.CreditCards.InstallmentPlan>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.InstallmentPlanId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.InstallmentNumber).HasColumnType("smallint");
        builder.HasOne<FinancialApp.Domain.Recurring.RecurringTransaction>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.RecurringTransactionId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(x => x.Tags).WithOne()
            .HasForeignKey(l => new { l.WorkspaceId, l.TransactionId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Tags).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(x => x.Splits).WithOne()
            .HasForeignKey(l => new { l.WorkspaceId, l.TransactionId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Splits).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(x => x.Shares).WithOne()
            .HasForeignKey(l => new { l.WorkspaceId, l.TransactionId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Shares).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Índices parciais da docs/09 §5.4 (listagem, saldo, relatórios, a pagar/receber, transferência).
        builder.Property(x => x.ExternalId).HasMaxLength(FinancialApp.Domain.Transactions.Transaction.ExternalIdMaxLength);
        builder.HasOne<FinancialApp.Domain.Imports.ImportBatch>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ImportBatchId }).HasPrincipalKey(b => new { b.WorkspaceId, b.Id }).OnDelete(DeleteBehavior.Restrict);

        // Deduplicação de importação (BR-IMP-004). Não é único: a decisão de importar um duplicado é da pessoa.
        builder.HasIndex(x => new { x.WorkspaceId, x.AccountId, x.ExternalId }).HasFilter("external_id IS NOT NULL AND NOT is_deleted").HasDatabaseName("ix_transactions_external_id");
        builder.HasIndex(x => new { x.WorkspaceId, x.Date }).HasFilter("NOT is_deleted").HasDatabaseName("ix_transactions_list");
        builder.HasIndex(x => new { x.WorkspaceId, x.AccountId, x.Date }).HasFilter("NOT is_deleted AND status <> 'Canceled'").HasDatabaseName("ix_transactions_balance");
        builder.HasIndex(x => new { x.WorkspaceId, x.CompetenceDate, x.CategoryId }).HasFilter("NOT is_deleted AND status <> 'Canceled'").HasDatabaseName("ix_transactions_competence");
        builder.HasIndex(x => new { x.WorkspaceId, x.Date }).HasFilter("status = 'Pending' AND NOT is_deleted").HasDatabaseName("ix_transactions_pending");
        builder.HasIndex(x => new { x.WorkspaceId, x.TransferGroupId }).HasFilter("transfer_group_id IS NOT NULL").HasDatabaseName("ix_transactions_transfer_group");
        builder.HasIndex(x => new { x.WorkspaceId, x.CreditCardInvoiceId }).HasFilter("NOT is_deleted").HasDatabaseName("ix_transactions_invoice");
        builder.HasIndex(x => new { x.WorkspaceId, x.CreditCardId }).HasFilter("NOT is_deleted AND status <> 'Canceled'").HasDatabaseName("ix_transactions_card_limit");
        builder.HasIndex(x => new { x.InstallmentPlanId, x.InstallmentNumber }).IsUnique().HasFilter("installment_plan_id IS NOT NULL AND NOT is_deleted").HasDatabaseName("ux_transactions_installment");

        // BR-REC-004: idempotência da materialização.
        builder.HasIndex(x => new { x.RecurringTransactionId, x.OccurrenceDate }).IsUnique().HasFilter("recurring_transaction_id IS NOT NULL AND NOT is_deleted").HasDatabaseName("ux_transactions_occurrence");
    }
}

internal sealed class TagConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Transactions.Tag>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Transactions.Tag> builder)
    {
        builder.ToTable("tags", Schemas.Ledger);
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Property(x => x.Name).HasMaxLength(FinancialApp.Domain.Transactions.Tag.NameMaxLength);
        builder.Property(x => x.NameNormalized).HasMaxLength(FinancialApp.Domain.Transactions.Tag.NameMaxLength);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);

        // BR-CAT-008: nome único por workspace, sem diferenciar maiúsculas nem acentos.
        builder.HasIndex(x => new { x.WorkspaceId, x.NameNormalized }).IsUnique();
    }
}

/// <summary><c>ledger.transaction_splits</c> (FIN-033): partes por categoria; FK composta impede categoria de outro espaço.</summary>
internal sealed class TransactionSplitConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Transactions.TransactionSplit>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Transactions.TransactionSplit> builder)
    {
        builder.ToTable("transaction_splits", Schemas.Ledger, t => t.HasCheckConstraint("ck_transaction_splits_amount", "amount > 0"));
        builder.HasKey(x => x.Id);
        builder.HasOne<FinancialApp.Domain.Categories.Category>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.CategoryId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TransactionId, x.CategoryId }).IsUnique();
        builder.HasIndex(x => new { x.WorkspaceId, x.CategoryId });
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Transactions.Attachment>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Transactions.Attachment> builder)
    {
        builder.ToTable("attachments", Schemas.Ledger, t =>
            t.HasCheckConstraint("ck_attachments_size", $"size_bytes BETWEEN 1 AND {FinancialApp.Domain.Transactions.Attachment.MaxSizeBytes}"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FileName).HasMaxLength(FinancialApp.Domain.Transactions.Attachment.FileNameMaxLength);
        builder.Property(x => x.ContentType).HasMaxLength(100);
        builder.Property(x => x.StorageKey).HasMaxLength(300);
        builder.HasIndex(x => x.StorageKey).IsUnique();
        builder.HasOne<FinancialApp.Domain.Transactions.Transaction>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.TransactionId })
            .HasPrincipalKey(t => new { t.WorkspaceId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.WorkspaceId, x.TransactionId });
    }
}

internal sealed class TransactionShareConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Transactions.TransactionShare>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Transactions.TransactionShare> builder)
    {
        builder.ToTable("transaction_shares", Schemas.Ledger, t => t.HasCheckConstraint("ck_transaction_shares_amount", "amount > 0"));
        builder.HasKey(x => x.Id);
        builder.HasOne<WorkspaceMember>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.MemberId })
            .HasPrincipalKey(m => new { m.WorkspaceId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TransactionId, x.MemberId }).IsUnique();
        builder.HasIndex(x => new { x.WorkspaceId, x.MemberId });
    }
}

internal sealed class MemberSettlementConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Family.MemberSettlement>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Family.MemberSettlement> builder)
    {
        builder.ToTable("member_settlements", Schemas.Ledger, t =>
        {
            t.HasCheckConstraint("ck_member_settlements_amount", "amount > 0");
            t.HasCheckConstraint("ck_member_settlements_members", "from_member_id <> to_member_id");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Notes).HasMaxLength(FinancialApp.Domain.Family.MemberSettlement.NotesMaxLength);
        builder.HasOne<WorkspaceMember>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.FromMemberId })
            .HasPrincipalKey(m => new { m.WorkspaceId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkspaceMember>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.ToMemberId })
            .HasPrincipalKey(m => new { m.WorkspaceId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.WorkspaceId, x.Date }).HasFilter("NOT is_deleted");
    }
}

internal sealed class TransactionTagConfiguration : IEntityTypeConfiguration<FinancialApp.Domain.Transactions.TransactionTag>
{
    public void Configure(EntityTypeBuilder<FinancialApp.Domain.Transactions.TransactionTag> builder)
    {
        builder.ToTable("transaction_tags", Schemas.Ledger);
        builder.HasKey(x => x.Id);
        builder.HasOne<FinancialApp.Domain.Transactions.Tag>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.TagId })
            .HasPrincipalKey(t => new { t.WorkspaceId, t.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.TransactionId, x.TagId }).IsUnique();
        builder.HasIndex(x => new { x.WorkspaceId, x.TagId });
    }
}

using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Transactions;

/// <summary>BR-TXN-001. <c>CardPayment</c> e <c>Refund</c> chegam com cartões (Fase F7).</summary>
public enum TransactionType
{
    Income = 1,
    Expense = 2,
    Transfer = 3,
    CardPayment = 4,
    Refund = 5,
}

/// <summary>BR-TXN-004: "atrasada" não é status, é derivado (<see cref="Transaction.IsOverdue"/>).</summary>
public enum TransactionStatus
{
    Pending = 1,
    Paid = 2,
    Canceled = 3,
}

public enum TransferDirection
{
    Out = 1,
    In = 2,
}

/// <summary>BR-TXN-019.</summary>
public enum TransactionSource
{
    Manual = 1,
    Recurring = 2,
    Installment = 3,
    Import = 4,
    OpenFinance = 5,
    System = 6,
}

/// <summary>Valor anterior e novo de um campo alterado em transação paga (BR-TXN-016, auditoria).</summary>
public sealed record FieldChange(string Field, string Before, string After);

/// <summary>
/// Movimentação financeira do workspace (BR-TXN-001..019). Valor sempre positivo: o efeito vem do tipo
/// (BR-GEN-001). <c>Date</c> é o vencimento enquanto pendente e a data de pagamento depois de paga (BR-TXN-006);
/// competência é separada (BR-TXN-007). Transferência = duas pernas com o mesmo <c>TransferGroupId</c> (BR-TXN-009).
/// </summary>
public sealed class Transaction : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int DescriptionMaxLength = 200;
    public const int NotesMaxLength = 2000;
    public const int MaxTags = 10;
    public const decimal MaxAmount = 999_999_999_999m;

    public const int MaxSplitParts = 10;
    public const int MaxShareParts = FinancialApp.Domain.Workspaces.Workspace.MaxMembers;

    private readonly List<TransactionTag> _tags = [];
    private readonly List<TransactionSplit> _splits = [];
    private readonly List<TransactionShare> _shares = [];

    private Transaction()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public TransactionType Type { get; private set; }

    public TransactionStatus Status { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public string DescriptionNormalized { get; private set; } = string.Empty;

    public Money Amount { get; private set; } = Money.Zero();

    public DateOnly Date { get; private set; }

    /// <summary>Vencimento original, preservado quando a data de pagamento difere (BR-TXN-006).</summary>
    public DateOnly? DueDate { get; private set; }

    public DateOnly CompetenceDate { get; private set; }

    public Guid? AccountId { get; private set; }

    public Guid? CategoryId { get; private set; }

    public Guid? TransferGroupId { get; private set; }

    /// <summary>Compra ou pagamento de fatura: cartão e fatura a que pertence (BR-TXN-003).</summary>
    public Guid? CreditCardId { get; private set; }

    public Guid? CreditCardInvoiceId { get; private set; }

    /// <summary>Parcela k de uma compra parcelada (BR-TXN-018).</summary>
    public Guid? InstallmentPlanId { get; private set; }

    public int? InstallmentNumber { get; private set; }

    /// <summary>Ocorrência de uma recorrência (BR-TXN-018): regra, data prevista e se foi editada à parte (BR-REC-006).</summary>
    public Guid? RecurringTransactionId { get; private set; }

    public DateOnly? OccurrenceDate { get; private set; }

    public bool IsRecurrenceException { get; private set; }

    public TransferDirection? TransferDirection { get; private set; }

    /// <summary>Membro a quem a movimentação pertence (BR-TXN-014); relatórios por membro usam este campo.</summary>
    public Guid? ResponsibleMemberId { get; private set; }

    public string? Notes { get; private set; }

    public TransactionSource Source { get; private set; }

    /// <summary>Identificador do lançamento no banco (FITID do OFX), para deduplicação de importação (BR-IMP-004).</summary>
    public string? ExternalId { get; private set; }

    /// <summary>Lote de importação que criou o lançamento (desfazer em até 7 dias, BR-IMP-006).</summary>
    public Guid? ImportBatchId { get; private set; }

    public IReadOnlyCollection<TransactionTag> Tags => _tags.AsReadOnly();

    /// <summary>Partes por categoria (FIN-033). Vazio: o lançamento inteiro é da <see cref="CategoryId"/>.</summary>
    public IReadOnlyCollection<TransactionSplit> Splits => _splits.AsReadOnly();

    /// <summary>T-303: rateio entre membros. Quem pagou é o responsável (<see cref="ResponsibleMemberId"/>).</summary>
    public IReadOnlyCollection<TransactionShare> Shares => _shares.AsReadOnly();

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsTransfer => Type == TransactionType.Transfer;

    /// <summary>Lançamento no cartão (compra): sem efeito em conta; o caixa sai no pagamento da fatura.</summary>
    public bool IsCardPurchase => CreditCardId is not null && Type == TransactionType.Expense;

    /// <summary>BR-TXN-004: pendente com vencimento antes de hoje (no fuso do workspace).</summary>
    public bool IsOverdue(DateOnly today) => Status == TransactionStatus.Pending && Date < today;

    /// <summary>Efeito no saldo da conta: entrada positiva, saída negativa (BR-ACC-004).</summary>
    public decimal SignedAmount => IsInflow(Type, TransferDirection) ? Amount.Amount : -Amount.Amount;

    public static bool IsInflow(TransactionType type, TransferDirection? direction) =>
        type is TransactionType.Income or TransactionType.Refund || (type == TransactionType.Transfer && direction == Transactions.TransferDirection.In);

    /// <summary>Receita ou despesa em conta (FIN-025/026). Categoria e conta já validadas pelo caso de uso.</summary>
    public static Result<Transaction> CreateEntry(
        Guid workspaceId,
        TransactionType type,
        string description,
        decimal amount,
        DateOnly date,
        DateOnly? competenceDate,
        TransactionStatus status,
        Guid accountId,
        Guid categoryId,
        Guid? responsibleMemberId,
        string? notes,
        TransactionSource source = TransactionSource.Manual)
    {
        Guard.NotEmpty(workspaceId);
        if (type is not (TransactionType.Income or TransactionType.Expense))
        {
            return TransactionErrors.UnsupportedType;
        }

        if (status == TransactionStatus.Canceled)
        {
            return TransactionErrors.InvalidStatus;
        }

        var transaction = new Transaction
        {
            WorkspaceId = workspaceId,
            Type = type,
            Status = status,
            Source = source,
            ResponsibleMemberId = responsibleMemberId,
        };
        var applied = transaction.ApplyCommon(description, amount, date, competenceDate, notes);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        transaction.AccountId = Guard.NotEmpty(accountId);
        transaction.CategoryId = Guard.NotEmpty(categoryId);
        transaction.RaiseExpenseRecorded();
        return transaction;
    }

    public const int ExternalIdMaxLength = 120;

    /// <summary>Lançamento vindo de extrato importado: já realizado (pago), com origem e lote registrados.</summary>
    public static Result<Transaction> CreateImported(
        Guid workspaceId,
        TransactionType type,
        string description,
        decimal amount,
        DateOnly date,
        Guid accountId,
        Guid categoryId,
        Guid? responsibleMemberId,
        Guid importBatchId,
        string? externalId)
    {
        var text = TextNormalizer.CollapseSpaces(description);
        var created = CreateEntry(workspaceId, type, text.Length > DescriptionMaxLength ? text[..DescriptionMaxLength] : text, amount, date, null, TransactionStatus.Paid, accountId, categoryId, responsibleMemberId, null, TransactionSource.Import);
        if (created.IsSuccess)
        {
            created.Value.ImportBatchId = Guard.NotEmpty(importBatchId);
            created.Value.ExternalId = string.IsNullOrWhiteSpace(externalId) ? null : externalId.Trim()[..Math.Min(externalId.Trim().Length, ExternalIdMaxLength)];
        }

        return created;
    }

    /// <summary>BR-TXN-009: duas pernas (saída e entrada), mesmo valor, data e status, contas diferentes.</summary>
    public static Result<(Transaction Out, Transaction In)> CreateTransfer(
        Guid workspaceId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        DateOnly date,
        TransactionStatus status,
        string? description,
        Guid? responsibleMemberId,
        string? notes)
    {
        Guard.NotEmpty(workspaceId);
        if (fromAccountId == toAccountId)
        {
            return TransactionErrors.SameAccount;
        }

        if (status == TransactionStatus.Canceled)
        {
            return TransactionErrors.InvalidStatus;
        }

        var group = Guid.CreateVersion7();
        var legs = new List<Transaction>();
        foreach (var (accountId, direction) in new[] { (fromAccountId, Transactions.TransferDirection.Out), (toAccountId, Transactions.TransferDirection.In) })
        {
            var leg = new Transaction
            {
                WorkspaceId = workspaceId,
                Type = TransactionType.Transfer,
                Status = status,
                Source = TransactionSource.Manual,
                AccountId = Guard.NotEmpty(accountId),
                TransferGroupId = group,
                TransferDirection = direction,
                ResponsibleMemberId = responsibleMemberId,
            };
            var applied = leg.ApplyCommon(string.IsNullOrWhiteSpace(description) ? DefaultTransferDescription : description, amount, date, null, notes);
            if (applied.IsFailure)
            {
                return applied.Error;
            }

            legs.Add(leg);
        }

        return (legs[0], legs[1]);
    }

    public const string DefaultTransferDescription = "Transferência";
    public const string DefaultCardPaymentDescription = "Pagamento de fatura";

    /// <summary>
    /// Compra no cartão (FIN-038/039). Paga por definição (BR-TXN-005): o compromisso de caixa é a fatura.
    /// Competência: à vista = data da compra (CLAUDE.md §5); parcela = mês de referência da sua fatura (BR-INST-005).
    /// </summary>
    public static Result<Transaction> CreateCardPurchase(
        Guid workspaceId,
        Guid creditCardId,
        Guid invoiceId,
        string description,
        decimal amount,
        DateOnly purchaseDate,
        DateOnly competenceDate,
        Guid categoryId,
        Guid? responsibleMemberId,
        string? notes,
        Guid? installmentPlanId = null,
        int? installmentNumber = null)
    {
        var transaction = new Transaction
        {
            WorkspaceId = Guard.NotEmpty(workspaceId),
            Type = TransactionType.Expense,
            Status = TransactionStatus.Paid,
            Source = installmentPlanId is null ? TransactionSource.Manual : TransactionSource.Installment,
            CreditCardId = Guard.NotEmpty(creditCardId),
            CreditCardInvoiceId = Guard.NotEmpty(invoiceId),
            CategoryId = Guard.NotEmpty(categoryId),
            InstallmentPlanId = installmentPlanId,
            InstallmentNumber = installmentNumber,
            ResponsibleMemberId = responsibleMemberId,
        };
        var applied = transaction.ApplyCommon(description, amount, purchaseDate, competenceDate, notes);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        transaction.RaiseExpenseRecorded();
        return transaction;
    }

    /// <summary>
    /// Estorno no cartão (BR-INST-009, FIN-043): crédito na fatura informada, na categoria da compra; abate do limite
    /// usado, da fatura e do realizado do orçamento no mês de competência.
    /// </summary>
    public static Result<Transaction> CreateCardRefund(
        Guid workspaceId,
        Guid creditCardId,
        Guid invoiceId,
        string description,
        decimal amount,
        DateOnly date,
        DateOnly competenceDate,
        Guid categoryId,
        Guid? responsibleMemberId)
    {
        // Sem vínculo com o plano: plano e número da parcela andam juntos (o estorno não é uma parcela).
        var transaction = new Transaction
        {
            WorkspaceId = Guard.NotEmpty(workspaceId),
            Type = TransactionType.Refund,
            Status = TransactionStatus.Paid,
            Source = TransactionSource.Installment,
            CreditCardId = Guard.NotEmpty(creditCardId),
            CreditCardInvoiceId = Guard.NotEmpty(invoiceId),
            CategoryId = Guard.NotEmpty(categoryId),
            ResponsibleMemberId = responsibleMemberId,
        };
        var applied = transaction.ApplyCommon(description, amount, date, competenceDate, null);
        return applied.IsFailure ? applied.Error : transaction;
    }

    /// <summary>FIN-043: parcela antecipada passa para a fatura atual (e para a competência dela).</summary>
    public Result AnticipateTo(Guid invoiceId, DateOnly competenceMonth)
    {
        if (InstallmentPlanId is null || !IsCardPurchase)
        {
            return TransactionErrors.NotACardPurchase;
        }

        if (Status == TransactionStatus.Canceled)
        {
            return TransactionErrors.Canceled;
        }

        CreditCardInvoiceId = Guard.NotEmpty(invoiceId);
        CompetenceDate = competenceMonth;
        RaiseExpenseRecorded();
        return Result.Success();
    }

    /// <summary>
    /// Ocorrência materializada de uma recorrência em conta: pendente, com data = data prevista (BR-REC-003).
    /// </summary>
    public static Result<Transaction> CreateOccurrence(
        Guid workspaceId,
        Guid recurringId,
        DateOnly occurrenceDate,
        TransactionType type,
        string description,
        decimal amount,
        Guid accountId,
        Guid categoryId,
        Guid? responsibleMemberId)
    {
        var created = CreateEntry(workspaceId, type, description, amount, occurrenceDate, null, TransactionStatus.Pending, accountId, categoryId, responsibleMemberId, null, TransactionSource.Recurring);
        if (created.IsSuccess)
        {
            created.Value.RecurringTransactionId = Guard.NotEmpty(recurringId);
            created.Value.OccurrenceDate = occurrenceDate;
        }

        return created;
    }

    /// <summary>Liga uma compra no cartão gerada por recorrência (ex.: assinatura de streaming) à regra.</summary>
    public void LinkToRecurrence(Guid recurringId, DateOnly occurrenceDate)
    {
        RecurringTransactionId = Guard.NotEmpty(recurringId);
        OccurrenceDate = occurrenceDate;
        Source = TransactionSource.Recurring;
    }

    /// <summary>BR-REC-006: editada "somente esta": a regra não a altera mais.</summary>
    public void MarkRecurrenceException()
    {
        if (RecurringTransactionId is not null)
        {
            IsRecurrenceException = true;
        }
    }

    /// <summary>
    /// Pagamento de fatura (BR-BILL-009): sai da conta e abate o saldo da fatura. Não é despesa: a despesa foi
    /// reconhecida na compra (sem dupla contagem).
    /// </summary>
    public static Result<Transaction> CreateCardPayment(
        Guid workspaceId,
        Guid accountId,
        Guid creditCardId,
        Guid invoiceId,
        decimal amount,
        DateOnly date,
        Guid? responsibleMemberId)
    {
        var transaction = new Transaction
        {
            WorkspaceId = Guard.NotEmpty(workspaceId),
            Type = TransactionType.CardPayment,
            Status = TransactionStatus.Paid,
            Source = TransactionSource.Manual,
            AccountId = Guard.NotEmpty(accountId),
            CreditCardId = Guard.NotEmpty(creditCardId),
            CreditCardInvoiceId = Guard.NotEmpty(invoiceId),
            ResponsibleMemberId = responsibleMemberId,
        };
        var applied = transaction.ApplyCommon(DefaultCardPaymentDescription, amount, date, null, null);
        return applied.IsFailure ? applied.Error : transaction;
    }

    /// <summary>
    /// Edição de compra no cartão. Mudar data pode mudar a fatura (o caso de uso informa a nova). Parcela de compra
    /// parcelada só muda descrição, categoria e observações (BR-INST-008: valor e data são do plano).
    /// </summary>
    public Result<IReadOnlyList<FieldChange>> UpdateCardPurchase(string description, decimal amount, DateOnly purchaseDate, DateOnly competenceDate, Guid invoiceId, Guid categoryId, string? notes)
    {
        if (!IsCardPurchase)
        {
            return TransactionErrors.NotACardPurchase;
        }

        if (Status == TransactionStatus.Canceled)
        {
            return TransactionErrors.Canceled;
        }

        if (InstallmentPlanId is not null && (amount != Amount.Amount || purchaseDate != Date))
        {
            return TransactionErrors.InstallmentFixed;
        }

        var before = Snapshot();
        var applied = ApplyCommon(description, amount, purchaseDate, competenceDate, notes);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        ClearSplitIfChanged(before.Amount, categoryId);
        ClearSharesIfChanged(before.Amount);
        CategoryId = Guard.NotEmpty(categoryId);
        CreditCardInvoiceId = Guard.NotEmpty(invoiceId);
        RaiseExpenseRecorded();
        return ChangesSince(before);
    }

    /// <summary>
    /// Edição de receita/despesa. Devolve as mudanças relevantes quando a transação já está paga (valor, data,
    /// conta), para auditoria (BR-TXN-016). Tipo não muda: para trocar, exclua e lance de novo.
    /// </summary>
    public Result<IReadOnlyList<FieldChange>> UpdateEntry(
        string description,
        decimal amount,
        DateOnly date,
        DateOnly? competenceDate,
        Guid accountId,
        Guid categoryId,
        Guid? responsibleMemberId,
        string? notes)
    {
        if (IsTransfer)
        {
            return TransactionErrors.UseTransferOperation;
        }

        if (Source == TransactionSource.System)
        {
            return TransactionErrors.SystemGenerated;
        }

        if (CreditCardId is not null)
        {
            return TransactionErrors.UseCardOperation;
        }

        if (Status == TransactionStatus.Canceled)
        {
            return TransactionErrors.Canceled;
        }

        var before = Snapshot();
        var applied = ApplyCommon(description, amount, date, competenceDate, notes);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        ClearSplitIfChanged(before.Amount, categoryId);
        ClearSharesIfChanged(before.Amount);
        AccountId = Guard.NotEmpty(accountId);
        CategoryId = Guard.NotEmpty(categoryId);
        ResponsibleMemberId = responsibleMemberId;
        if (responsibleMemberId is null)
        {
            // Sem quem pagou, o rateio perde a referência.
            _shares.Clear();
        }
        RaiseExpenseRecorded();
        return ChangesSince(before);
    }

    /// <summary>Edição de uma perna de transferência; o caso de uso aplica às duas, atomicamente (BR-TXN-009).</summary>
    public Result<IReadOnlyList<FieldChange>> UpdateTransferLeg(Guid accountId, decimal amount, DateOnly date, string? description, string? notes)
    {
        if (!IsTransfer)
        {
            return TransactionErrors.NotATransfer;
        }

        if (Status == TransactionStatus.Canceled)
        {
            return TransactionErrors.Canceled;
        }

        var before = Snapshot();
        var applied = ApplyCommon(string.IsNullOrWhiteSpace(description) ? DefaultTransferDescription : description, amount, date, null, notes);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        AccountId = Guard.NotEmpty(accountId);
        return ChangesSince(before);
    }

    /// <summary>Pendente → paga em <paramref name="paidDate"/>; o vencimento original fica em <see cref="DueDate"/>.</summary>
    public Result Pay(DateOnly paidDate)
    {
        if (CreditCardId is not null)
        {
            return TransactionErrors.CardHasNoPaymentStatus;
        }

        if (Status != TransactionStatus.Pending)
        {
            return Status == TransactionStatus.Paid ? TransactionErrors.AlreadyPaid : TransactionErrors.Canceled;
        }

        DueDate ??= Date;
        Date = paidDate;
        Status = TransactionStatus.Paid;
        return Result.Success();
    }

    /// <summary>Paga → pendente, voltando ao vencimento original.</summary>
    public Result Unpay()
    {
        if (CreditCardId is not null)
        {
            return TransactionErrors.CardHasNoPaymentStatus;
        }

        if (Status != TransactionStatus.Paid)
        {
            return TransactionErrors.NotPaid;
        }

        Date = DueDate ?? Date;
        DueDate = null;
        Status = TransactionStatus.Pending;
        return Result.Success();
    }

    /// <summary>BR-TXN-015: fica no histórico, sem efeito em saldos, orçamento ou relatórios.</summary>
    public Result Cancel()
    {
        if (Status == TransactionStatus.Canceled)
        {
            return TransactionErrors.Canceled;
        }

        Status = TransactionStatus.Canceled;
        return Result.Success();
    }

    /// <summary>Reatribui a categoria (arquivamento com remapeamento, FIN-036).</summary>
    public void Recategorize(Guid categoryId)
    {
        if (!IsTransfer)
        {
            CategoryId = Guard.NotEmpty(categoryId);
            RaiseExpenseRecorded();
        }
    }

    /// <summary>
    /// Arquivamento com remapeamento (BR-CAT-006) num lançamento dividido: partes das categorias arquivadas vão para o
    /// destino, somando com a parte que já esteja nele; se sobrar uma só parte, a divisão deixa de existir.
    /// </summary>
    public void RemapSplit(IReadOnlySet<Guid> from, Guid to)
    {
        Guard.NotEmpty(to);
        foreach (var part in _splits.Where(p => from.Contains(p.CategoryId)).ToList())
        {
            var existing = _splits.FirstOrDefault(p => p.CategoryId == to);
            if (existing is null)
            {
                part.MoveTo(to);
            }
            else
            {
                existing.Add(part.Amount);
                _splits.Remove(part);
            }
        }

        CategoryId = _splits.Count == 0 ? (CategoryId is { } c && from.Contains(c) ? to : CategoryId) : _splits.OrderByDescending(p => p.Amount).First().CategoryId;
        if (_splits.Count == 1)
        {
            _splits.Clear();
        }

        RaiseExpenseRecorded();
    }

    /// <summary>BR-TXN-012: até 10 tags, sem repetição.</summary>
    /// <summary>
    /// FIN-033: divide o lançamento entre categorias. As partes (2 a 10, categorias distintas, valores positivos com até
    /// 2 casas) precisam somar exatamente o total; a categoria principal passa a ser a da maior parte. Lista vazia
    /// desfaz a divisão. Categorias já validadas pelo caso de uso.
    /// </summary>
    public Result SetSplit(IReadOnlyList<(Guid CategoryId, decimal Amount)> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (Type is not (TransactionType.Income or TransactionType.Expense) || Source == TransactionSource.System)
        {
            return TransactionErrors.SplitNotAllowed;
        }

        if (Status == TransactionStatus.Canceled)
        {
            return TransactionErrors.Canceled;
        }

        if (InstallmentPlanId is not null)
        {
            return TransactionErrors.SplitInstallment;
        }

        if (parts.Count == 0)
        {
            _splits.Clear();
            return Result.Success();
        }

        if (parts.Count is < 2 or > MaxSplitParts || parts.Select(p => p.CategoryId).Distinct().Count() != parts.Count)
        {
            return TransactionErrors.InvalidSplitParts;
        }

        if (parts.Any(p => p.Amount <= 0m || decimal.Round(p.Amount, 2) != p.Amount))
        {
            return TransactionErrors.InvalidAmount;
        }

        var total = parts.Sum(p => p.Amount);
        if (total != Amount.Amount)
        {
            return TransactionErrors.SplitMismatch(total, Amount.Amount);
        }

        _splits.Clear();
        _splits.AddRange(parts.Select(p => new TransactionSplit(WorkspaceId, Id, Guard.NotEmpty(p.CategoryId), p.Amount)));
        CategoryId = parts.OrderByDescending(p => p.Amount).First().CategoryId;
        RaiseExpenseRecorded();
        return Result.Success();
    }

    /// <summary>Quem pagou uma compra no cartão (a edição de compra não muda o responsável por si só).</summary>
    public void ChangeResponsible(Guid memberId) => ResponsibleMemberId = Guard.NotEmpty(memberId);

    /// <summary>
    /// T-303: rateia a despesa entre membros (2 a 6, distintos, valores positivos com até 2 casas) somando exatamente o
    /// total. Quem pagou é o responsável e precisa estar definido; ele pode ou não ter parte. Lista vazia desfaz o
    /// rateio. Membros já validados pelo caso de uso.
    /// </summary>
    public Result SetShares(IReadOnlyList<(Guid MemberId, decimal Amount)> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (Type != TransactionType.Expense || Source == TransactionSource.System)
        {
            return TransactionErrors.ShareNotAllowed;
        }

        if (Status == TransactionStatus.Canceled)
        {
            return TransactionErrors.Canceled;
        }

        if (InstallmentPlanId is not null)
        {
            return TransactionErrors.ShareInstallment;
        }

        if (parts.Count == 0)
        {
            _shares.Clear();
            return Result.Success();
        }

        if (ResponsibleMemberId is null)
        {
            return TransactionErrors.SharePayerRequired;
        }

        if (parts.Count is < 2 or > MaxShareParts || parts.Select(p => p.MemberId).Distinct().Count() != parts.Count)
        {
            return TransactionErrors.InvalidShareParts;
        }

        if (parts.Any(p => p.Amount <= 0m || decimal.Round(p.Amount, 2) != p.Amount))
        {
            return TransactionErrors.InvalidAmount;
        }

        var total = parts.Sum(p => p.Amount);
        if (total != Amount.Amount)
        {
            return TransactionErrors.ShareMismatch(total, Amount.Amount);
        }

        _shares.Clear();
        _shares.AddRange(parts.Select(p => new TransactionShare(WorkspaceId, Id, Guard.NotEmpty(p.MemberId), p.Amount)));
        return Result.Success();
    }

    public Result SetTags(IReadOnlyCollection<Guid> tagIds)
    {
        var distinct = tagIds.Distinct().ToList();
        if (distinct.Count > MaxTags)
        {
            return TransactionErrors.TooManyTags;
        }

        _tags.RemoveAll(t => !distinct.Contains(t.TagId));
        foreach (var tagId in distinct.Where(id => _tags.All(t => t.TagId != id)))
        {
            _tags.Add(new TransactionTag(WorkspaceId, Id, tagId));
        }

        return Result.Success();
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }

    /// <summary>Despesa nova ou alterada: o orçamento do mês de competência reavalia os alertas (BR-BUD-006).</summary>
    private void RaiseExpenseRecorded()
    {
        if (Type == TransactionType.Expense && Status != TransactionStatus.Canceled)
        {
            Raise(new ExpenseRecorded(WorkspaceId, Id, new DateOnly(CompetenceDate.Year, CompetenceDate.Month, 1)));
        }
    }

    private Result ApplyCommon(string description, decimal amount, DateOnly date, DateOnly? competenceDate, string? notes)
    {
        var text = TextNormalizer.CollapseSpaces(description);
        if (text.Length is < 1 or > DescriptionMaxLength)
        {
            return TransactionErrors.InvalidDescription;
        }

        if (amount <= 0m || amount > MaxAmount || decimal.Round(amount, Money.MinorUnits) != amount)
        {
            return TransactionErrors.InvalidAmount;
        }

        if (date == default)
        {
            return TransactionErrors.InvalidDate;
        }

        var trimmedNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmedNotes is { Length: > NotesMaxLength })
        {
            return TransactionErrors.NotesTooLong;
        }

        Description = text;
        DescriptionNormalized = TextNormalizer.Normalize(text);
        Amount = Money.Of(amount);

        // Em transação paga, a data editada é a de pagamento; o vencimento original (DueDate) é mantido.
        Date = date;

        CompetenceDate = competenceDate ?? date;
        Notes = trimmedNotes;
        return Result.Success();
    }

    private (decimal Amount, DateOnly Date, Guid? AccountId) Snapshot() => (Amount.Amount, Date, AccountId);

    /// <summary>Mudou o valor: o rateio deixa de fechar e é desfeito.</summary>
    private void ClearSharesIfChanged(decimal previousAmount)
    {
        if (_shares.Count > 0 && Amount.Amount != previousAmount)
        {
            _shares.Clear();
        }
    }

    /// <summary>Mudou o valor ou a categoria principal: a divisão deixa de fechar e é desfeita.</summary>
    private void ClearSplitIfChanged(decimal previousAmount, Guid newCategoryId)
    {
        if (_splits.Count > 0 && (Amount.Amount != previousAmount || CategoryId != newCategoryId))
        {
            _splits.Clear();
        }
    }

    private Result<IReadOnlyList<FieldChange>> ChangesSince((decimal Amount, DateOnly Date, Guid? AccountId) before)
    {
        if (Status != TransactionStatus.Paid)
        {
            return Result.Success<IReadOnlyList<FieldChange>>([]);
        }

        var changes = new List<FieldChange>();
        if (before.Amount != Amount.Amount)
        {
            changes.Add(new FieldChange("amount", before.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), Amount.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (before.Date != Date)
        {
            changes.Add(new FieldChange("date", before.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (before.AccountId != AccountId)
        {
            changes.Add(new FieldChange("accountId", before.AccountId?.ToString() ?? string.Empty, AccountId?.ToString() ?? string.Empty));
        }

        return changes;
    }
}

/// <summary>
/// Despesa criada ou alterada. O instante fica a cargo da gravação no outbox (as operações do lançamento não
/// recebem relógio; ver <c>DomainEventsToOutboxInterceptor</c>).
/// </summary>
[DomainEventName("ledger.expense-recorded.v1")]
public sealed record ExpenseRecorded(Guid WorkspaceId, Guid TransactionId, DateOnly CompetenceMonth) : IWorkspaceEvent
{
    public DateTimeOffset OccurredAt { get; init; }
}

/// <summary>Parte de um lançamento dividido entre categorias (FIN-033): mesma competência e status do lançamento.</summary>
public sealed class TransactionSplit : Entity, IWorkspaceOwned
{
    private TransactionSplit()
    {
    }

    internal TransactionSplit(Guid workspaceId, Guid transactionId, Guid categoryId, decimal amount)
    {
        WorkspaceId = workspaceId;
        TransactionId = transactionId;
        CategoryId = categoryId;
        Amount = amount;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid TransactionId { get; private set; }

    public Guid CategoryId { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>Remapeamento ao arquivar uma categoria movendo os lançamentos (BR-CAT-006).</summary>
    public void MoveTo(Guid categoryId) => CategoryId = Guard.NotEmpty(categoryId);

    internal void Add(decimal amount) => Amount += amount;
}

/// <summary>Parte de um membro numa despesa rateada (T-303).</summary>
public sealed class TransactionShare : Entity, IWorkspaceOwned
{
    private TransactionShare()
    {
    }

    internal TransactionShare(Guid workspaceId, Guid transactionId, Guid memberId, decimal amount)
    {
        WorkspaceId = workspaceId;
        TransactionId = transactionId;
        MemberId = memberId;
        Amount = amount;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid TransactionId { get; private set; }

    public Guid MemberId { get; private set; }

    public decimal Amount { get; private set; }
}

/// <summary>Vínculo transação ↔ tag (BR-TXN-012, BR-CAT-008).</summary>
public sealed class TransactionTag : Entity, IWorkspaceOwned
{
    private TransactionTag()
    {
    }

    internal TransactionTag(Guid workspaceId, Guid transactionId, Guid tagId)
    {
        WorkspaceId = workspaceId;
        TransactionId = transactionId;
        TagId = Guard.NotEmpty(tagId);
    }

    public Guid WorkspaceId { get; private set; }

    public Guid TransactionId { get; private set; }

    public Guid TagId { get; private set; }
}

/// <summary>Etiqueta livre do workspace (BR-CAT-008): nome único sem diferenciar maiúsculas, 1 a 30 caracteres.</summary>
public sealed class Tag : Entity, IWorkspaceOwned
{
    public const int NameMaxLength = 30;

    private Tag()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string NameNormalized { get; private set; } = string.Empty;

    public static Result<Tag> Create(Guid workspaceId, string name)
    {
        var text = TextNormalizer.CollapseSpaces(name).TrimStart('#');
        if (text.Length is < 1 or > NameMaxLength)
        {
            return TransactionErrors.InvalidTagName;
        }

        return new Tag { WorkspaceId = Guard.NotEmpty(workspaceId), Name = text, NameNormalized = TextNormalizer.Normalize(text) };
    }
}

public static class TransactionErrors
{
    public static readonly Error InvalidDescription = Error.Validation("Transaction.InvalidDescription", $"Informe uma descrição de 1 a {Transaction.DescriptionMaxLength} caracteres.");
    public static readonly Error InvalidAmount = Error.Validation("Transaction.InvalidAmount", "Informe um valor maior que zero, com até 2 casas decimais.");
    public static readonly Error InvalidDate = Error.Validation("Transaction.InvalidDate", "Informe a data.");
    public static readonly Error PaidInFuture = Error.Validation("Transaction.PaidInFuture", "Lançamento pago não pode ter data no futuro. Deixe como pendente ou use a data de hoje.");
    public static readonly Error NotesTooLong = Error.Validation("Transaction.NotesTooLong", $"Observações com até {Transaction.NotesMaxLength} caracteres.");
    public static readonly Error UnsupportedType = Error.Validation("Transaction.UnsupportedType", "Tipo de lançamento não suportado aqui.");
    public static readonly Error InvalidStatus = Error.Validation("Transaction.InvalidStatus", "Um lançamento novo é pendente ou pago.");
    public static readonly Error SameAccount = Error.Validation("Transaction.SameAccount", "Escolha contas de origem e destino diferentes.");
    public static readonly Error SplitNotAllowed = Error.Validation("Transaction.SplitNotAllowed", "Só receitas e despesas podem ser divididas entre categorias.");
    public static readonly Error SplitInstallment = Error.Validation("Transaction.SplitInstallment", "Parcelas de compras parceladas não podem ser divididas.");
    public static readonly Error InvalidSplitParts = Error.Validation("Transaction.InvalidSplitParts", $"Divida em 2 a {Transaction.MaxSplitParts} partes, cada uma numa categoria diferente.");

    public static readonly Error ShareNotAllowed = Error.Validation("Transaction.ShareNotAllowed", "Só despesas podem ser rateadas entre membros.");
    public static readonly Error ShareInstallment = Error.Validation("Transaction.ShareInstallment", "Parcelas de compras parceladas não podem ser rateadas.");
    public static readonly Error SharePayerRequired = Error.Validation("Transaction.SharePayerRequired", "Defina quem pagou (o responsável pelo lançamento) antes de ratear.");
    public static readonly Error InvalidShareParts = Error.Validation("Transaction.InvalidShareParts", $"Rateie entre 2 e {Transaction.MaxShareParts} membros diferentes.");
    public static readonly Error ShareMemberNotFound = Error.Validation("Transaction.ShareMemberNotFound", "Todos do rateio precisam ser membros ativos deste espaço.");

    public static Error ShareMismatch(decimal parts, decimal total)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        return Error.Validation("Transaction.ShareMismatch", $"As partes somam {parts.ToString("C2", culture)}, mas o lançamento é de {total.ToString("C2", culture)}: diferença de {Math.Abs(total - parts).ToString("C2", culture)}.");
    }

    public static Error SplitMismatch(decimal parts, decimal total)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        return Error.Validation("Transaction.SplitMismatch", $"As partes somam {parts.ToString("C2", culture)}, mas o lançamento é de {total.ToString("C2", culture)}: diferença de {Math.Abs(total - parts).ToString("C2", culture)}.");
    }

    public static readonly Error TooManyTags = Error.Validation("Transaction.TooManyTags", $"Use no máximo {Transaction.MaxTags} etiquetas por lançamento.");
    public static readonly Error InvalidTagName = Error.Validation("Transaction.InvalidTagName", $"Etiquetas têm de 1 a {Tag.NameMaxLength} caracteres.");
    public static readonly Error AccountNotFound = Error.Validation("Transaction.AccountNotFound", "Conta não encontrada ou arquivada.");
    public static readonly Error CategoryNotFound = Error.Validation("Transaction.CategoryNotFound", "Categoria não encontrada ou arquivada.");
    public static readonly Error CategoryKindMismatch = Error.Validation("Transaction.CategoryKindMismatch", "Use uma categoria de receita para receitas e de despesa para despesas.");
    public static readonly Error ResponsibleNotFound = Error.Validation("Transaction.ResponsibleNotFound", "Responsável não é membro ativo deste espaço.");
    public static readonly Error NotFound = Error.NotFound("Transaction.NotFound", "Lançamento não encontrado.");
    public static readonly Error AlreadyPaid = Error.Conflict("Transaction.AlreadyPaid", "O lançamento já está pago.");
    public static readonly Error NotPaid = Error.Conflict("Transaction.NotPaid", "O lançamento não está pago.");
    public static readonly Error Canceled = Error.Conflict("Transaction.Canceled", "O lançamento está cancelado.");
    public static readonly Error UseTransferOperation = Error.Conflict("Transaction.IsTransfer", "Transferências são alteradas pela operação de transferência (as duas pontas juntas).");
    public static readonly Error SystemGenerated = Error.Conflict("Transaction.SystemGenerated", "Ajustes automáticos não são editados: exclua e faça um novo ajuste de saldo.");
    public static readonly Error NotACardPurchase = Error.Conflict("Transaction.NotACardPurchase", "O lançamento não é uma compra no cartão.");
    public static readonly Error UseCardOperation = Error.Conflict("Transaction.IsCard", "Compras e pagamentos de fatura são alterados pela página do cartão.");
    public static readonly Error CardHasNoPaymentStatus = Error.Conflict("Transaction.CardHasNoPaymentStatus", "Compras no cartão não são pagas uma a uma: pague a fatura.");
    public static readonly Error InstallmentFixed = Error.Conflict("Transaction.InstallmentFixed", "Valor e data de parcela vêm da compra parcelada. Para mudar, exclua a compra e lance de novo.");
    public static readonly Error NotATransfer = Error.Conflict("Transaction.NotATransfer", "O lançamento não é uma transferência.");
    public static readonly Error NotOwner = Error.Forbidden("Transaction.NotOwner", "Como membro, você só altera lançamentos que registrou ou pelos quais é responsável.");
    public static readonly Error ConcurrentChange = Error.Conflict("Transaction.ConcurrentChange", "Este lançamento foi alterado por outra pessoa. Recarregue e tente de novo.");
}

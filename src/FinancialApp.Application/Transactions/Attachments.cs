using System.Security.Cryptography;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Transactions;

/// <summary>
/// Armazenamento privado dos arquivos de anexo (ADR-017: volume local do servidor). As chaves são geradas pela
/// aplicação (<see cref="Attachment.StorageKey"/>); nada vindo do usuário vira caminho.
/// </summary>
public interface IAttachmentStorage
{
    Task SaveAsync(string key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>Nulo se o arquivo não existir.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);

    /// <summary>Remove todos os arquivos de um workspace (expurgo, LGPD).</summary>
    Task DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken);
}

public sealed record AttachmentView(Guid Id, string FileName, string ContentType, long SizeBytes, DateTimeOffset CreatedAt);

public sealed record TransactionAttachments(IReadOnlyList<AttachmentView> Items, bool CanModify);

/// <summary>Arquivo pronto para download; quem chama descarta o fluxo.</summary>
public sealed record AttachmentContent(string FileName, string ContentType, Stream Content);

/// <summary>FIN-032: anexa um comprovante (PDF ou imagem até 10 MB, até 5 por lançamento, BR-TXN-013).</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record UploadAttachmentCommand(Guid TransactionId, string FileName, Stream Content) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.TransactionsWrite)]
public sealed record DeleteAttachmentCommand(Guid AttachmentId) : ICommand<Result>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetTransactionAttachmentsQuery(Guid TransactionId) : IQuery<Result<TransactionAttachments>>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record DownloadAttachmentQuery(Guid AttachmentId) : IQuery<Result<AttachmentContent>>;

public sealed class AttachmentHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    TransactionSupport support,
    IAttachmentStorage storage,
    IAuditService audit)
    : ICommandHandler<UploadAttachmentCommand, Result<Guid>>,
      ICommandHandler<DeleteAttachmentCommand, Result>,
      IQueryHandler<GetTransactionAttachmentsQuery, Result<TransactionAttachments>>,
      IQueryHandler<DownloadAttachmentQuery, Result<AttachmentContent>>
{
    public async Task<Result<Guid>> Handle(UploadAttachmentCommand command, CancellationToken cancellationToken)
    {
        var transaction = await db.Set<Transaction>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == command.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return TransactionErrors.NotFound;
        }

        var allowed = await support.EnsureCanModifyAsync(transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        if (await db.Set<Attachment>().CountAsync(a => a.TransactionId == transaction.Id, cancellationToken) >= Attachment.MaxPerTransaction)
        {
            return AttachmentErrors.LimitReached;
        }

        var content = await ReadLimitedAsync(command.Content, cancellationToken);
        if (content is null)
        {
            return AttachmentErrors.InvalidSize;
        }

        var created = Attachment.Create(tenant.WorkspaceId, transaction.Id, command.FileName, content, SHA256.HashData(content));
        if (created.IsFailure)
        {
            return created.Error;
        }

        var attachment = created.Value;
        await storage.SaveAsync(attachment.StorageKey, content, cancellationToken);
        db.Set<Attachment>().Add(attachment);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Sem registro no banco o arquivo ficaria órfão.
            await storage.DeleteAsync(attachment.StorageKey, CancellationToken.None);
            throw;
        }

        await audit.RecordAsync(
            new AuditEntry("ledger.attachment.added", nameof(Attachment), attachment.Id, new Dictionary<string, string> { ["transaction"] = transaction.Id.ToString() }),
            cancellationToken);
        return attachment.Id;
    }

    /// <summary>
    /// Exclusão definitiva (registro e arquivo): o comprovante não tem tela de restauração e guardá-lo sem uso só
    /// aumentaria a exposição de dados (ADR-017).
    /// </summary>
    public async Task<Result> Handle(DeleteAttachmentCommand command, CancellationToken cancellationToken)
    {
        var attachment = await db.Set<Attachment>().SingleOrDefaultAsync(a => a.Id == command.AttachmentId, cancellationToken);
        if (attachment is null)
        {
            return AttachmentErrors.NotFound;
        }

        var transaction = await db.Set<Transaction>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == attachment.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return AttachmentErrors.NotFound;
        }

        var allowed = await support.EnsureCanModifyAsync(transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        db.Set<Attachment>().Remove(attachment);
        await db.SaveChangesAsync(cancellationToken);
        await storage.DeleteAsync(attachment.StorageKey, cancellationToken);
        await audit.RecordAsync(
            new AuditEntry("ledger.attachment.deleted", nameof(Attachment), attachment.Id, new Dictionary<string, string> { ["transaction"] = transaction.Id.ToString() }),
            cancellationToken);
        return Result.Success();
    }

    public async Task<Result<TransactionAttachments>> Handle(GetTransactionAttachmentsQuery query, CancellationToken cancellationToken)
    {
        var transaction = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Id == query.TransactionId)
            .Select(t => new { t.CreatedByUserId, t.ResponsibleMemberId })
            .SingleOrDefaultAsync(cancellationToken);
        if (transaction is null)
        {
            return TransactionErrors.NotFound;
        }

        var items = await db.Set<Attachment>().AsNoTracking()
            .Where(a => a.TransactionId == query.TransactionId)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new AttachmentView(a.Id, a.FileName, a.ContentType, a.SizeBytes, a.CreatedAt))
            .ToListAsync(cancellationToken);
        var canModify = support.CanModify(transaction.CreatedByUserId, transaction.ResponsibleMemberId, await support.MyMemberIdAsync(cancellationToken));
        return new TransactionAttachments(items, canModify);
    }

    public async Task<Result<AttachmentContent>> Handle(DownloadAttachmentQuery query, CancellationToken cancellationToken)
    {
        // O filtro global restringe ao workspace atual: anexo de outro espaço simplesmente não existe aqui.
        var attachment = await db.Set<Attachment>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == query.AttachmentId, cancellationToken);
        if (attachment is null)
        {
            return AttachmentErrors.NotFound;
        }

        var stream = await storage.OpenReadAsync(attachment.StorageKey, cancellationToken);
        return stream is null
            ? AttachmentErrors.NotFound
            : new AttachmentContent(attachment.FileName, attachment.ContentType, stream);
    }

    /// <summary>Lê no máximo <see cref="Attachment.MaxSizeBytes"/>; nulo se o arquivo for maior.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > Attachment.MaxSizeBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}

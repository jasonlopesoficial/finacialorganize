using System.Text;
using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Transactions;

/// <summary>
/// Comprovante anexado a uma transação (FIN-032, BR-TXN-013). O arquivo fica fora do banco, num armazenamento privado,
/// sob uma chave gerada pela aplicação; aqui ficam só os metadados e o hash para conferência de integridade.
/// </summary>
public sealed class Attachment : Entity, IWorkspaceOwned, IAuditable
{
    public const int MaxPerTransaction = 5;
    public const long MaxSizeBytes = 10 * 1024 * 1024;
    public const int FileNameMaxLength = 200;

    private Attachment()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid TransactionId { get; private set; }

    /// <summary>Nome original sanitizado, só para exibição e download; nunca usado como caminho.</summary>
    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    /// <summary>Chave no armazenamento: <c>{workspaceId}/{attachmentId}</c>, sem nada vindo do usuário.</summary>
    public string StorageKey { get; private set; } = string.Empty;

    public byte[] Sha256 { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    /// <summary>
    /// Cria o anexo depois de conferir tamanho, extensão e assinatura do conteúdo (magic bytes). O tipo vem do conteúdo,
    /// nunca do <c>Content-Type</c> informado pelo navegador.
    /// </summary>
    public static Result<Attachment> Create(Guid workspaceId, Guid transactionId, string? fileName, ReadOnlySpan<byte> content, byte[] sha256)
    {
        if (content.Length == 0 || content.Length > MaxSizeBytes)
        {
            return AttachmentErrors.InvalidSize;
        }

        var name = SanitizeFileName(fileName);
        if (name is null)
        {
            return AttachmentErrors.InvalidName;
        }

        var detected = AttachmentFileType.Detect(content);
        if (detected is null || !AttachmentFileType.ExtensionMatches(name, detected))
        {
            return AttachmentErrors.UnsupportedType;
        }

        var attachment = new Attachment
        {
            WorkspaceId = Guard.NotEmpty(workspaceId),
            TransactionId = Guard.NotEmpty(transactionId),
            FileName = name,
            ContentType = detected.ContentType,
            SizeBytes = content.Length,
            Sha256 = sha256,
        };
        attachment.StorageKey = $"{workspaceId:N}/{attachment.Id:N}";
        return attachment;
    }

    /// <summary>Tira caminho, caracteres de controle e reservados; limita o tamanho preservando a extensão.</summary>
    public static string? SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var lastSeparator = fileName.LastIndexOfAny(['/', '\\']);
        var bare = lastSeparator >= 0 ? fileName[(lastSeparator + 1)..] : fileName;
        var builder = new StringBuilder(bare.Length);
        foreach (var c in bare)
        {
            if (!char.IsControl(c) && "<>:\"|?*".IndexOf(c) < 0)
            {
                builder.Append(c);
            }
        }

        var clean = builder.ToString().Trim().TrimStart('.');
        if (clean.Length == 0)
        {
            return null;
        }

        if (clean.Length > FileNameMaxLength)
        {
            var dot = clean.LastIndexOf('.');
            var extension = dot > 0 && clean.Length - dot <= 10 ? clean[dot..] : string.Empty;
            clean = clean[..(FileNameMaxLength - extension.Length)] + extension;
        }

        return clean;
    }
}

/// <summary>Tipos aceitos (BR-TXN-013), reconhecidos pela assinatura do arquivo.</summary>
public sealed record AttachmentFileType(string ContentType, string[] Extensions)
{
    public static readonly AttachmentFileType Pdf = new("application/pdf", [".pdf"]);
    public static readonly AttachmentFileType Png = new("image/png", [".png"]);
    public static readonly AttachmentFileType Jpeg = new("image/jpeg", [".jpg", ".jpeg"]);
    public static readonly AttachmentFileType Webp = new("image/webp", [".webp"]);
    public static readonly AttachmentFileType Heic = new("image/heic", [".heic", ".heif"]);

    /// <summary>Extensões aceitas, para o seletor de arquivo da interface.</summary>
    public static readonly string AcceptList = ".pdf,.png,.jpg,.jpeg,.webp,.heic,.heif";

    private static readonly string[] HeicBrands = ["heic", "heix", "heim", "heis", "mif1", "msf1"];

    /// <summary>Reconhece o tipo pelos primeiros bytes; nulo se não for um dos tipos aceitos.</summary>
    public static AttachmentFileType? Detect(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith("%PDF-"u8))
        {
            return Pdf;
        }

        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return Png;
        }

        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return Jpeg;
        }

        if (content.Length >= 12 && content.StartsWith("RIFF"u8) && content[8..12].SequenceEqual("WEBP"u8))
        {
            return Webp;
        }

        if (content.Length >= 12 && content[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = Encoding.ASCII.GetString(content[8..12]);
            if (HeicBrands.Contains(brand))
            {
                return Heic;
            }
        }

        return null;
    }

    public static bool ExtensionMatches(string fileName, AttachmentFileType type)
    {
        var dot = fileName.LastIndexOf('.');
        return dot >= 0 && type.Extensions.Contains(fileName[dot..].ToLowerInvariant());
    }
}

public static class AttachmentErrors
{
    public static readonly Error InvalidSize = Error.Validation("Attachment.InvalidSize", "O arquivo deve ter até 10 MB.");
    public static readonly Error InvalidName = Error.Validation("Attachment.InvalidName", "O arquivo precisa ter um nome.");
    public static readonly Error UnsupportedType = Error.Validation(
        "Attachment.UnsupportedType", "Envie um PDF ou uma imagem (PNG, JPG, WEBP ou HEIC). O conteúdo do arquivo precisa corresponder à extensão.");
    public static readonly Error LimitReached = Error.Validation("Attachment.LimitReached", $"Cada lançamento aceita até {Attachment.MaxPerTransaction} anexos.");
    public static readonly Error NotFound = Error.NotFound("Attachment.NotFound", "Anexo não encontrado.");
}

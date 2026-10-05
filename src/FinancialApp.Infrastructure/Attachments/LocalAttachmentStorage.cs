using System.Text.RegularExpressions;
using FinancialApp.Application.Transactions;
using Microsoft.Extensions.Options;

namespace FinancialApp.Infrastructure.Attachments;

public sealed class AttachmentStorageOptions
{
    public const string SectionName = "Attachments";

    /// <summary>
    /// Diretório raiz dos anexos (ADR-017). Em produção, um volume próprio montado no contêiner
    /// (<c>/var/lib/financialapp/attachments</c>), fora do webroot e incluído no backup.
    /// </summary>
    public string RootPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "App_Data", "attachments");
}

/// <summary>
/// Anexos no sistema de arquivos local (ADR-017). Grava em arquivo temporário e renomeia, para que um download nunca
/// veja um arquivo pela metade. As chaves têm formato fixo <c>{guid}/{guid}</c>, conferido antes de virar caminho.
/// </summary>
public sealed partial class LocalAttachmentStorage(IOptions<AttachmentStorageOptions> options) : IAttachmentStorage
{
    private string Root => Path.GetFullPath(options.Value.RootPath);

    public async Task SaveAsync(string key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, content.ToArray(), cancellationToken);
        File.Move(temp, path, overwrite: false);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        Stream? stream = File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public Task DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(Root, workspaceId.ToString("N"));
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    private string PathFor(string key)
    {
        if (!KeyFormat().IsMatch(key))
        {
            throw new ArgumentException("Chave de anexo inválida.", nameof(key));
        }

        return Path.Combine(Root, key.Replace('/', Path.DirectorySeparatorChar));
    }

    [GeneratedRegex("^[0-9a-f]{32}/[0-9a-f]{32}$")]
    private static partial Regex KeyFormat();
}

using System.Text;
using FinancialApp.Domain.Transactions;

namespace FinancialApp.UnitTests.Domain.Transactions;

/// <summary>BR-TXN-013: o tipo vem da assinatura do arquivo e precisa bater com a extensão.</summary>
public sealed class AttachmentTests
{
    private static readonly Guid Workspace = Guid.CreateVersion7();
    private static readonly Guid Transaction = Guid.CreateVersion7();

    public static TheoryData<byte[], string, string> Accepted => new()
    {
        { Encoding.ASCII.GetBytes("%PDF-1.4 resto"), "nota.PDF", "application/pdf" },
        { [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00], "foto.png", "image/png" },
        { [0xFF, 0xD8, 0xFF, 0xE0, 0x00], "foto.jpeg", "image/jpeg" },
        { [.. "RIFF"u8, 0x10, 0x00, 0x00, 0x00, .. "WEBPVP8 "u8], "foto.webp", "image/webp" },
        { [0x00, 0x00, 0x00, 0x18, .. "ftypheic"u8, 0x00], "foto.heic", "image/heic" },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void Recognizes_allowed_types_by_signature(byte[] content, string name, string contentType)
    {
        var attachment = Attachment.Create(Workspace, Transaction, name, content, [1]).Value;

        attachment.ContentType.ShouldBe(contentType);
        attachment.SizeBytes.ShouldBe(content.Length);
        attachment.StorageKey.ShouldBe($"{Workspace:N}/{attachment.Id:N}");
    }

    [Theory]
    [InlineData("nota.pdf")]
    [InlineData("nota.exe")]
    public void Rejects_executable_even_with_allowed_extension(string name) =>
        Attachment.Create(Workspace, Transaction, name, [0x4D, 0x5A, 0x90, 0x00], [1]).Error.ShouldBe(AttachmentErrors.UnsupportedType);

    [Fact]
    public void Rejects_extension_that_does_not_match_content() =>
        Attachment.Create(Workspace, Transaction, "foto.pdf", [0xFF, 0xD8, 0xFF, 0xE0], [1]).Error.ShouldBe(AttachmentErrors.UnsupportedType);

    [Theory]
    [InlineData("../../etc/passwd.pdf", "passwd.pdf")]
    [InlineData("C:\\Users\\ana\\recibo.pdf", "recibo.pdf")]
    [InlineData("  .oculto.pdf ", "oculto.pdf")]
    [InlineData("re<ci>bo|\u0001.pdf", "recibo.pdf")]
    public void Sanitizes_file_names(string raw, string expected) =>
        Attachment.SanitizeFileName(raw).ShouldBe(expected);

    [Fact]
    public void Long_names_keep_the_extension()
    {
        var name = Attachment.SanitizeFileName(new string('a', 300) + ".pdf")!;

        name.Length.ShouldBe(Attachment.FileNameMaxLength);
        name.ShouldEndWith(".pdf");
    }
}

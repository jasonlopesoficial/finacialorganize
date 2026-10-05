using System.Text;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Attachments;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Privacy;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Transactions;

/// <summary>FIN-032: comprovantes com tipo real conferido, limite por lançamento, papéis, isolamento e expurgo.</summary>
public sealed class AttachmentTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << /Type /Catalog >> endobj\n%%EOF\n");
    private static readonly byte[] Executable = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "financialapp-attachments-" + Guid.NewGuid().ToString("N"));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;
    private Guid _transaction;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Configure<AttachmentStorageOptions>(o => o.RootPath = _root);
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família");
        await using var owner = As(_owner.Id);
        await owner.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        var account = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 1000m, new DateOnly(2026, 1, 1)))).Value;
        Guid category;
        await using (var read = db.CreateContext(_family.Id))
        {
            category = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao.supermercado").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        _transaction = (await owner.HandleAsync<CreateTransactionCommand, Result<Guid>>(
            new CreateTransactionCommand(TransactionType.Expense, "Mercado", 150m, new DateOnly(2026, 1, 5), true, account, category))).Value;
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Pdf_is_stored_outside_the_database_and_downloaded_intact()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var owner = As(_owner.Id);
        var id = (await UploadAsync(owner, "../../etc/Comprovante Pix.pdf", Pdf)).Value;

        var list = (await QueryAsync(owner, new GetTransactionAttachmentsQuery(_transaction))).Value;
        var view = list.Items.ShouldHaveSingleItem();
        view.FileName.ShouldBe("Comprovante Pix.pdf");
        view.ContentType.ShouldBe("application/pdf");
        list.CanModify.ShouldBeTrue();

        var download = (await QueryAsync(owner, new DownloadAttachmentQuery(id))).Value;
        await using (download.Content)
        {
            using var copy = new MemoryStream();
            await download.Content.CopyToAsync(copy, ct);
            copy.ToArray().ShouldBe(Pdf);
        }

        File.Exists(Path.Combine(_root, _family.Id.ToString("N"), id.ToString("N"))).ShouldBeTrue();
        (await QueryAsync(owner, new GetTransactionsQuery())).Value.Items.Single(t => t.Id == _transaction).AttachmentCount.ShouldBe(1);
        await using var read = db.CreateContext(_family.Id);
        (await read.AuditLogs.AnyAsync(a => a.Action == "ledger.attachment.added", ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Executable_renamed_to_pdf_is_rejected()
    {
        await using var owner = As(_owner.Id);
        (await UploadAsync(owner, "comprovante.pdf", Executable)).Error.ShouldBe(AttachmentErrors.UnsupportedType);
        (await UploadAsync(owner, "vazio.pdf", [])).Error.ShouldBe(AttachmentErrors.InvalidSize);
        (await UploadAsync(owner, "grande.pdf", [.. Pdf, .. new byte[Attachment.MaxSizeBytes]])).Error.ShouldBe(AttachmentErrors.InvalidSize);
        Directory.Exists(_root).ShouldBeFalse("nada recusado chega ao disco");
    }

    [Fact]
    public async Task Sixth_attachment_is_refused_and_deleting_frees_a_slot_and_the_file()
    {
        await using var owner = As(_owner.Id);
        var ids = new List<Guid>();
        for (var i = 1; i <= Attachment.MaxPerTransaction; i++)
        {
            ids.Add((await UploadAsync(owner, $"nota-{i}.pdf", Pdf)).Value);
        }

        (await UploadAsync(owner, "nota-6.pdf", Pdf)).Error.ShouldBe(AttachmentErrors.LimitReached);

        (await owner.HandleAsync<DeleteAttachmentCommand, Result>(new DeleteAttachmentCommand(ids[0]))).IsSuccess.ShouldBeTrue();
        File.Exists(Path.Combine(_root, _family.Id.ToString("N"), ids[0].ToString("N"))).ShouldBeFalse();
        (await UploadAsync(owner, "nota-6.pdf", Pdf)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Viewer_downloads_but_cannot_upload_and_member_only_touches_own_transactions()
    {
        var viewer = await JoinAsync("vera@exemplo.com", WorkspaceRole.Viewer);
        var member = await JoinAsync("bia@exemplo.com", WorkspaceRole.Member);
        Guid id;
        await using (var owner = As(_owner.Id))
        {
            id = (await UploadAsync(owner, "nota.pdf", Pdf)).Value;
        }

        await using (var viewerScope = As(viewer.Id))
        {
            (await UploadAsync(viewerScope, "nota.pdf", Pdf)).Error.Code.ShouldBe("Workspace.PermissionDenied");
            var list = (await QueryAsync(viewerScope, new GetTransactionAttachmentsQuery(_transaction))).Value;
            list.Items.Count.ShouldBe(1);
            list.CanModify.ShouldBeFalse();
            await (await QueryAsync(viewerScope, new DownloadAttachmentQuery(id))).Value.Content.DisposeAsync();
        }

        await using var memberScope = As(member.Id);
        (await UploadAsync(memberScope, "nota.pdf", Pdf)).Error.ShouldBe(TransactionErrors.NotOwner);
        (await memberScope.HandleAsync<DeleteAttachmentCommand, Result>(new DeleteAttachmentCommand(id))).Error.ShouldBe(TransactionErrors.NotOwner);
    }

    [Fact]
    public async Task Attachment_of_another_workspace_is_invisible_and_purge_removes_the_files()
    {
        Guid id;
        await using (var owner = As(_owner.Id))
        {
            id = (await UploadAsync(owner, "nota.pdf", Pdf)).Value;
        }

        var stranger = await CreateAsync(_factory, "estranho@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outro");
        await using (var strangerScope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            (await QueryAsync(strangerScope, new DownloadAttachmentQuery(id))).Error.ShouldBe(AttachmentErrors.NotFound);
            (await strangerScope.HandleAsync<DeleteAttachmentCommand, Result>(new DeleteAttachmentCommand(id))).Error.ShouldBe(AttachmentErrors.NotFound);
            (await UploadAsync(strangerScope, "nota.pdf", Pdf)).Error.ShouldBe(TransactionErrors.NotFound);
        }

        await using (var owner = As(_owner.Id))
        {
            await owner.ServiceProvider.GetRequiredService<WorkspaceDataPurger>().PurgeAsync(TestContext.Current.CancellationToken);
        }

        Directory.Exists(Path.Combine(_root, _family.Id.ToString("N"))).ShouldBeFalse();
    }

    private AsyncServiceScope As(Guid userId) => ActingAs.Scope(_factory, userId, _family.Id);

    private async Task<Result<Guid>> UploadAsync(AsyncServiceScope scope, string name, byte[] content)
    {
        await using var stream = new MemoryStream(content);
        return await scope.HandleAsync<UploadAttachmentCommand, Result<Guid>>(new UploadAttachmentCommand(_transaction, name, stream));
    }

    private async Task<ApplicationUser> JoinAsync(string email, WorkspaceRole role)
    {
        var user = await CreateAsync(_factory, email, withWorkspace: false);
        await using var context = db.CreateContext(_family.Id);
        var workspace = await context.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == _family.Id, TestContext.Current.CancellationToken);
        workspace.AddMember(user.Id, email, role, MemberRelationship.Adult, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return user;
    }

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}

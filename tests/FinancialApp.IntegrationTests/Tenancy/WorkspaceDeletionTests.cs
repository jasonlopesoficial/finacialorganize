using FinancialApp.Application.Accounts;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Privacy;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

/// <summary>BR-WS-009: exclusão de espaço com senha e nome, bloqueio de 30 dias cancelável e expurgo pelo job.</summary>
public sealed class WorkspaceDeletionTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _admin = null!;
    private Workspace _family = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _admin = await CreateAsync(_factory, "admin@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família Lopes", WorkspaceType.Family, (_admin.Id, WorkspaceRole.Admin));
        await using var owner = As(_owner);
        (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 100m, new DateOnly(2026, 10, 1)))).IsSuccess.ShouldBeTrue();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Owner_confirms_with_name_and_password_then_the_space_is_locked_until_canceled()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var admin = As(_admin))
        {
            (await admin.HandleAsync<RequestWorkspaceDeletionCommand, Result<DateTimeOffset>>(new RequestWorkspaceDeletionCommand(Password, "Família Lopes")))
                .Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<RequestWorkspaceDeletionCommand, Result<DateTimeOffset>>(new RequestWorkspaceDeletionCommand(Password, "Família")))
                .Error.ShouldBe(WorkspaceErrors.DeletionConfirmationMismatch);
            (await owner.HandleAsync<RequestWorkspaceDeletionCommand, Result<DateTimeOffset>>(new RequestWorkspaceDeletionCommand("senha errada", "família lopes")))
                .Error.Code.ShouldBe("Workspace.WrongPassword");
            (await owner.HandleAsync<RequestWorkspaceDeletionCommand, Result<DateTimeOffset>>(new RequestWorkspaceDeletionCommand(Password, " familia  LOPES ")))
                .Value.ShouldBe(_clock.GetUtcNow().AddDays(30));
        }

        await using (var read = db.CreateContext(_family.Id))
        {
            (await read.Set<Workspace>().SingleAsync(w => w.Id == _family.Id, ct)).Status.ShouldBe(WorkspaceStatus.PendingDeletion);
            (await read.Set<Subscription>().SingleAsync(ct)).Status.ShouldBe(SubscriptionStatus.Canceled, "a assinatura é cancelada no pedido");
            (await read.AuditLogs.CountAsync(a => a.Action == "workspace.deletion-requested", ct)).ShouldBe(2, "a tentativa com senha errada também é auditada");
        }

        await using (var admin = As(_admin))
        {
            (await admin.HandleQueryAsync<GetAccountsQuery, Result<AccountsOverview>>(new GetAccountsQuery())).Error.ShouldBe(WorkspaceErrors.PendingDeletion);
            var status = (await admin.HandleQueryAsync<GetWorkspaceDeletionQuery, Result<WorkspaceDeletionView>>(new GetWorkspaceDeletionQuery())).Value;
            status.Pending.ShouldBeTrue();
            status.IsOwner.ShouldBeFalse();
            (await admin.HandleAsync<CancelWorkspaceDeletionCommand, Result>(new CancelWorkspaceDeletionCommand())).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<CancelWorkspaceDeletionCommand, Result>(new CancelWorkspaceDeletionCommand())).IsSuccess.ShouldBeTrue();
            (await owner.HandleQueryAsync<GetWorkspaceDeletionQuery, Result<WorkspaceDeletionView>>(new GetWorkspaceDeletionQuery())).Value.Pending.ShouldBeFalse();
            (await owner.HandleQueryAsync<GetAccountsQuery, Result<AccountsOverview>>(new GetAccountsQuery())).Error.Code
                .ShouldBe("Subscription.Required", "o espaço volta, mas a assinatura cancelada no pedido precisa ser reativada");
        }
    }

    [Fact]
    public async Task After_30_days_the_job_erases_the_financial_data()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<RequestWorkspaceDeletionCommand, Result<DateTimeOffset>>(new RequestWorkspaceDeletionCommand(Password, "Família Lopes"))).IsSuccess.ShouldBeTrue();
        }

        _clock.Advance(TimeSpan.FromDays(29));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<WorkspacePurgeJob>().RunAsync(ct)).ShouldBe(0, "ainda na carência");
        }

        _clock.Advance(TimeSpan.FromDays(2));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<WorkspacePurgeJob>().RunAsync(ct)).ShouldBe(1);
        }

        await using var read = db.CreateContext(_family.Id);
        var workspace = await read.Set<Workspace>().SingleAsync(w => w.Id == _family.Id, ct);
        workspace.Status.ShouldBe(WorkspaceStatus.Deleted);
        workspace.Name.ShouldBe("Espaço excluído");
        (await read.Set<FinancialApp.Domain.Accounts.Account>().IgnoreQueryFilters().CountAsync(a => a.WorkspaceId == _family.Id, ct)).ShouldBe(0);
        (await read.Set<Subscription>().CountAsync(ct)).ShouldBe(1, "cobrança é retida pelo prazo legal");

        await using var owner2 = _factory.Services.CreateAsyncScope();
        (await owner2.ServiceProvider.GetRequiredService<IWorkspaceDirectory>().GetMembershipsAsync(_owner.Id, ct)).ShouldBeEmpty();
    }

    private AsyncServiceScope As(ApplicationUser user) => ActingAs.Scope(_factory, user.Id, _family.Id);
}

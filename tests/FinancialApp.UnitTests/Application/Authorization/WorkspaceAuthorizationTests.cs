using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.UnitTests.Application.Common;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.UnitTests.Application.Authorization;

public sealed class WorkspaceAuthorizationTests
{
    [Theory]
    [InlineData(WorkspaceRole.Owner, true)]
    [InlineData(WorkspaceRole.Admin, true)]
    [InlineData(WorkspaceRole.Member, false)]
    [InlineData(WorkspaceRole.Viewer, false)]
    public async Task Members_manage_permission_follows_the_role_matrix(WorkspaceRole role, bool allowed)
    {
        using var host = new HandlerTestHost();
        host.SignedInAs(role);

        var result = await Handle(host, new ManageMembers());

        result.IsSuccess.ShouldBe(allowed);
        if (!allowed)
        {
            result.Error.Code.ShouldBe("Workspace.PermissionDenied");
        }
    }

    [Fact]
    public async Task Removed_or_foreign_user_is_denied()
    {
        using var host = new HandlerTestHost();
        host.SignedInAs(role: null);

        var result = await Handle(host, new ManageMembers());

        result.Error.Code.ShouldBe("Workspace.AccessDenied");
        result.Error.Type.ShouldBe(ErrorType.Forbidden);
    }

    [Fact]
    public async Task No_workspace_selected_is_denied()
    {
        using var host = new HandlerTestHost();

        (await Handle(host, new ManageMembers())).Error.Code.ShouldBe("Workspace.NotSelected");
    }

    [Fact]
    public async Task Messages_without_permission_attribute_skip_workspace_checks()
    {
        using var host = new HandlerTestHost();

        (await Handle(host, new PublicCommand())).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Authorization_runs_before_validation()
    {
        using var host = new HandlerTestHost();
        host.SignedInAs(WorkspaceRole.Viewer);

        var result = await Handle(host, new ManageMembers(Name: ""));

        result.Error.Code.ShouldBe("Workspace.PermissionDenied", "papel sem permissão não deve nem ver erros de validação");
    }

    [Theory]
    [InlineData(WorkspaceRole.Admin, Permission.AdminsManage, false)]
    [InlineData(WorkspaceRole.Admin, Permission.BillingManage, false)]
    [InlineData(WorkspaceRole.Admin, Permission.WorkspaceDelete, false)]
    [InlineData(WorkspaceRole.Admin, Permission.AccountsManage, true)]
    [InlineData(WorkspaceRole.Member, Permission.TransactionsWrite, true)]
    [InlineData(WorkspaceRole.Member, Permission.AccountsManage, false)]
    [InlineData(WorkspaceRole.Member, Permission.ImportsRun, true)]
    [InlineData(WorkspaceRole.Viewer, Permission.WorkspaceView, true)]
    [InlineData(WorkspaceRole.Viewer, Permission.SimulationsRun, true)]
    [InlineData(WorkspaceRole.Viewer, Permission.TransactionsWrite, false)]
    [InlineData(WorkspaceRole.Owner, Permission.WorkspaceDelete, true)]
    public void Role_matrix_matches_business_rules(WorkspaceRole role, Permission permission, bool expected) =>
        RolePermissions.Allows(role, permission).ShouldBe(expected);

    private static async Task<Result> Handle<TCommand>(HandlerTestHost host, TCommand command)
        where TCommand : ICommand<Result>
    {
        using var scope = host.Provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<TCommand, Result>>().Handle(command, CancellationToken.None);
    }
}

[RequiresPermission(Permission.MembersManage)]
public sealed record ManageMembers(string Name = "ok") : ICommand<Result>;

public sealed class ManageMembersValidator : AbstractValidator<ManageMembers>
{
    public ManageMembersValidator() => RuleFor(x => x.Name).NotEmpty();
}

public sealed class ManageMembersHandler : ICommandHandler<ManageMembers, Result>
{
    public Task<Result> Handle(ManageMembers command, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
}

public sealed record PublicCommand : ICommand<Result>;

public sealed class PublicCommandHandler : ICommandHandler<PublicCommand, Result>
{
    public Task<Result> Handle(PublicCommand command, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
}

using FinancialApp.Application;
using FinancialApp.Application.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace FinancialApp.UnitTests.Application.Common;

/// <summary>Container com os handlers do assembly de teste e dublês para usuário, tenant e diretório de workspaces.</summary>
public sealed class HandlerTestHost : IDisposable
{
    public HandlerTestHost(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Tenant);
        services.AddSingleton(User);
        services.AddSingleton(Directory);
        configure?.Invoke(services);
        services.AddApplication(typeof(HandlerTestHost).Assembly);
        Subscriptions.GetAccessAsync(Arg.Any<CancellationToken>()).Returns(SubscriptionAccess.Full);
        services.Replace(ServiceDescriptor.Singleton(Subscriptions));
        // Sem ValidateOnBuild: o assembly de testes tem handlers de vários testes, cada um com suas dependências.
        Provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public ITenantContext Tenant { get; } = Substitute.For<ITenantContext>();

    public ICurrentUser User { get; } = Substitute.For<ICurrentUser>();

    public IWorkspaceDirectory Directory { get; } = Substitute.For<IWorkspaceDirectory>();

    /// <summary>Acesso da assinatura (padrão: completo).</summary>
    public ISubscriptionAccessReader Subscriptions { get; } = Substitute.For<ISubscriptionAccessReader>();

    public ServiceProvider Provider { get; }

    /// <summary>Simula usuário autenticado no workspace com o papel informado (nulo = não é membro).</summary>
    public void SignedInAs(WorkspaceRole? role)
    {
        var workspaceId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();
        Tenant.HasWorkspace.Returns(true);
        Tenant.WorkspaceId.Returns(workspaceId);
        User.UserId.Returns(userId);
        User.IsAuthenticated.Returns(true);
        Directory.GetRoleAsync(workspaceId, userId, Arg.Any<CancellationToken>()).Returns(role);
    }

    public void Dispose() => Provider.Dispose();
}

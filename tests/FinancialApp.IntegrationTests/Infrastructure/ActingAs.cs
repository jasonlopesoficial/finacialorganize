using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Tenancy;
using FinancialApp.Web.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinancialApp.IntegrationTests.Infrastructure;

/// <summary>Usuário atual sobrescrevível em testes; sem sobrescrita, usa o comportamento real (HttpContext/circuito).</summary>
public sealed class OverridableCurrentUser(CurrentUser real) : ICurrentUser
{
    public Guid? Override { get; set; }

    public bool IsAuthenticated => Override is not null || real.IsAuthenticated;

    public Guid? UserId => Override ?? real.UserId;
}

public static class ActingAs
{
    /// <summary>Registra o <see cref="OverridableCurrentUser"/> na fábrica (usar em <c>configureServices</c>).</summary>
    public static void Enable(IServiceCollection services)
    {
        services.AddScoped<CurrentUser>();
        services.AddScoped<OverridableCurrentUser>();
        services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(sp => sp.GetRequiredService<OverridableCurrentUser>()));
    }

    /// <summary>Escopo de DI agindo como <paramref name="userId"/> no workspace informado.</summary>
    public static AsyncServiceScope Scope(FinancialAppFactory factory, Guid userId, Guid? workspaceId = null)
    {
        var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<OverridableCurrentUser>().Override = userId;
        if (workspaceId is { } id)
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(id);
        }

        return scope;
    }

    public static Task<TResult> HandleAsync<TCommand, TResult>(this AsyncServiceScope scope, TCommand command)
        where TCommand : FinancialApp.Application.Common.Messaging.ICommand<TResult>
        where TResult : FinancialApp.Domain.Common.Result =>
        scope.ServiceProvider.GetRequiredService<FinancialApp.Application.Common.Messaging.ICommandHandler<TCommand, TResult>>()
            .Handle(command, TestContext.Current.CancellationToken);

    public static Task<TResult> HandleQueryAsync<TQuery, TResult>(this AsyncServiceScope scope, TQuery query)
        where TQuery : FinancialApp.Application.Common.Messaging.IQuery<TResult>
        where TResult : FinancialApp.Domain.Common.Result =>
        scope.ServiceProvider.GetRequiredService<FinancialApp.Application.Common.Messaging.IQueryHandler<TQuery, TResult>>()
            .Handle(query, TestContext.Current.CancellationToken);
}

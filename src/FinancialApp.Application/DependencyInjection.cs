using System.Reflection;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Application;

public static class DependencyInjection
{
    /// <summary>Registra handlers (já decorados com validação) e validadores do assembly informado.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services, Assembly? assembly = null)
    {
        assembly ??= typeof(DependencyInjection).Assembly;

        services.AddScoped<CurrentMembership>();
        services.AddScoped<WorkspaceAuthorization>();
        services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Scoped, includeInternalTypes: true);

        // Ordem de execução: autorização → validação → handler.
        services.AddHandlers(assembly, typeof(ICommandHandler<,>), typeof(ValidationCommandHandlerDecorator<,>), typeof(AuthorizationCommandHandlerDecorator<,>));
        services.AddHandlers(assembly, typeof(IQueryHandler<,>), typeof(ValidationQueryHandlerDecorator<,>), typeof(AuthorizationQueryHandlerDecorator<,>));
        services.AddDomainEventHandlers(assembly);

        return services;
    }

    /// <summary>Handlers de eventos de domínio (processados pelo outbox). Vários handlers por evento são permitidos.</summary>
    public static IServiceCollection AddDomainEventHandlers(this IServiceCollection services, Assembly assembly)
    {
        var registrations = assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false })
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>))
                .Select(i => (Implementation: t, Service: i)));

        foreach (var (implementation, service) in registrations)
        {
            services.AddScoped(service, implementation);
        }

        return services;
    }

    private static void AddHandlers(this IServiceCollection services, Assembly assembly, Type handlerInterface, Type validation, Type authorization)
    {
        var registrations = assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false })
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == handlerInterface)
                .Select(i => (Implementation: t, Service: i)));

        foreach (var (implementation, service) in registrations)
        {
            services.AddScoped(implementation);
            var closedValidation = validation.MakeGenericType(service.GetGenericArguments());
            var closedAuthorization = authorization.MakeGenericType(service.GetGenericArguments());
            services.AddScoped(service, sp =>
            {
                var validated = ActivatorUtilities.CreateInstance(sp, closedValidation, sp.GetRequiredService(implementation));
                return ActivatorUtilities.CreateInstance(sp, closedAuthorization, validated);
            });
        }
    }
}

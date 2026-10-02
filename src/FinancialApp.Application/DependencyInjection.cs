using System.Reflection;
using FinancialApp.Application.Common.Messaging;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Application;

public static class DependencyInjection
{
    /// <summary>Registra handlers (já decorados com validação) e validadores do assembly informado.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services, Assembly? assembly = null)
    {
        assembly ??= typeof(DependencyInjection).Assembly;

        services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Scoped, includeInternalTypes: true);
        services.AddHandlers(assembly, typeof(ICommandHandler<,>), typeof(ValidationCommandHandlerDecorator<,>));
        services.AddHandlers(assembly, typeof(IQueryHandler<,>), typeof(ValidationQueryHandlerDecorator<,>));

        return services;
    }

    private static void AddHandlers(this IServiceCollection services, Assembly assembly, Type handlerInterface, Type decorator)
    {
        var registrations = assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false })
            .Where(t => !t.IsGenericType || t.GetGenericTypeDefinition() != decorator)
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == handlerInterface)
                .Select(i => (Implementation: t, Service: i)));

        foreach (var (implementation, service) in registrations)
        {
            services.AddScoped(implementation);
            var closedDecorator = decorator.MakeGenericType(service.GetGenericArguments());
            services.AddScoped(service, sp =>
                ActivatorUtilities.CreateInstance(sp, closedDecorator, sp.GetRequiredService(implementation)));
        }
    }
}

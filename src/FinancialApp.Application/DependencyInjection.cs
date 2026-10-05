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
        services.AddScoped<ScopedExecutionGate>();
        services.AddScoped<FinancialApp.Application.Common.Abstractions.WorkspaceClock>();
        services.AddScoped<FinancialApp.Application.Transactions.TransactionSupport>();
        services.AddScoped<FinancialApp.Application.Family.FamilySharingGate>();
        services.AddScoped<FinancialApp.Application.CreditCards.InvoiceLedger>();
        services.AddScoped<FinancialApp.Application.Recurring.RecurringMaterializer>();
        services.AddScoped<FinancialApp.Application.Budgets.BudgetCalculator>();
        services.AddScoped<FinancialApp.Application.CashFlow.CashFlowInputBuilder>();
        services.AddScoped<FinancialApp.Application.CashFlow.VariableHistory>();
        services.AddScoped<FinancialApp.Application.Health.HealthInputBuilder>();
        services.AddScoped<FinancialApp.Application.Goals.GoalAmounts>();
        services.AddScoped<FinancialApp.Application.Wealth.ExpenseHistory>();
        services.AddScoped<FinancialApp.Application.Wealth.ReserveService>();
        services.AddScoped<FinancialApp.Application.Wealth.NetWorthService>();
        services.AddScoped<FinancialApp.Application.Recovery.RecoveryPlanService>();
        services.AddScoped<FinancialApp.Application.Insights.InsightService>();
        services.AddScoped<FinancialApp.Application.Notifications.NotificationDispatcher>();
        services.AddScoped<FinancialApp.Application.Notifications.DueAlertService>();
        services.AddScoped<FinancialApp.Application.Health.FinancialHealthService>();
        services.AddScoped<FinancialApp.Application.CashFlow.CashFlowAlertService>();
        services.AddScoped<FinancialApp.Application.Onboarding.DiagnosisService>();
        services.AddScoped<FinancialApp.Application.Imports.ImportRowBuilder>();
        services.AddScoped<WorkspaceAuthorization>();
        services.AddScoped<FinancialApp.Application.Billing.ISubscriptionAccessReader, FinancialApp.Application.Billing.SubscriptionAccessReader>();
        services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Scoped, includeInternalTypes: true);

        // Ordem de execução: serialização no escopo → autorização → validação → handler.
        services.AddHandlers(assembly, typeof(ICommandHandler<,>), typeof(ValidationCommandHandlerDecorator<,>), typeof(AuthorizationCommandHandlerDecorator<,>), typeof(SerializedCommandHandlerDecorator<,>));
        services.AddHandlers(assembly, typeof(IQueryHandler<,>), typeof(ValidationQueryHandlerDecorator<,>), typeof(AuthorizationQueryHandlerDecorator<,>), typeof(SerializedQueryHandlerDecorator<,>));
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

    private static void AddHandlers(this IServiceCollection services, Assembly assembly, Type handlerInterface, Type validation, Type authorization, Type serialization)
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
            var closedSerialization = serialization.MakeGenericType(service.GetGenericArguments());
            services.AddScoped(service, sp =>
            {
                var validated = ActivatorUtilities.CreateInstance(sp, closedValidation, sp.GetRequiredService(implementation));
                var authorized = ActivatorUtilities.CreateInstance(sp, closedAuthorization, validated);
                return ActivatorUtilities.CreateInstance(sp, closedSerialization, authorized);
            });
        }
    }
}

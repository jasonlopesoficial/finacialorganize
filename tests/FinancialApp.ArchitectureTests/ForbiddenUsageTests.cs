using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace FinancialApp.ArchitectureTests;

/// <summary>
/// Proibições do CLAUDE.md §4–§5 verificadas no IL compilado (Mono.Cecil), pois dependem de chamadas de método,
/// não só de referências de tipo.
/// </summary>
public sealed class ForbiddenUsageTests
{
    /// <summary>
    /// Tipos autorizados a chamar <c>IgnoreQueryFilters</c>. <c>WorkspaceDirectory</c> é o único que ignora o filtro de
    /// tenant (consultas por natureza entre workspaces, sempre restritas ao usuário ou ao token).
    /// </summary>
    private static readonly HashSet<string> IgnoreQueryFiltersAllowlist =
    [
        "FinancialApp.Infrastructure.Tenancy.WorkspaceDirectory",
        "FinancialApp.Infrastructure.Billing.BillingDirectory",
        "FinancialApp.Infrastructure.Recurring.RecurringDirectory",

        // Só o filtro de exclusão lógica (para apagar de fato após a carência da LGPD), sempre no tenant atual.
        "FinancialApp.Infrastructure.Privacy.WorkspaceDataPurger",

        // Área administrativa: só cadastro, membros, assinatura e webhooks (LayerDependencyTests proíbe dados financeiros).
        "FinancialApp.Infrastructure.Admin.AdminDirectory",
    ];

    [Fact]
    public void System_clock_is_never_read_directly()
    {
        string[] forbidden =
        [
            "System.DateTime System.DateTime::get_Now()",
            "System.DateTime System.DateTime::get_UtcNow()",
            "System.DateTime System.DateTime::get_Today()",
            "System.DateTimeOffset System.DateTimeOffset::get_Now()",
            "System.DateTimeOffset System.DateTimeOffset::get_UtcNow()",
        ];

        var violations = FindCalls(Assemblies.Production, call => forbidden.Contains(call.FullName));

        violations.ShouldBeEmpty("Use TimeProvider (datas no fuso do workspace). Violações: " + string.Join("; ", violations));
    }

    [Fact]
    public void Query_filters_are_only_ignored_in_allowlisted_code()
    {
        var violations = FindCalls(
                Assemblies.Production,
                call => call.Name == "IgnoreQueryFilters" && call.DeclaringType.Name == "EntityFrameworkQueryableExtensions")
            // Métodos async viram tipos aninhados (Tipo/<Metodo>d__N): compara pelo tipo externo.
            .Where(v => !IgnoreQueryFiltersAllowlist.Contains(v.Split("::")[0].Split('/')[0]))
            .ToList();

        violations.ShouldBeEmpty("IgnoreQueryFilters fora da allowlist quebra o isolamento de tenant. Violações: " + string.Join("; ", violations));
    }

    [Fact]
    public void Domain_never_uses_binary_floating_point()
    {
        var floatingTypes = new[] { typeof(float), typeof(double) };

        var violations = Assemblies.Domain.GetTypes()
            .SelectMany(t => t.GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m switch
                {
                    PropertyInfo p => floatingTypes.Contains(Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType),
                    FieldInfo f => floatingTypes.Contains(Nullable.GetUnderlyingType(f.FieldType) ?? f.FieldType),
                    MethodInfo mi => floatingTypes.Contains(mi.ReturnType) || mi.GetParameters().Any(p => floatingTypes.Contains(p.ParameterType)),
                    _ => false,
                })
                .Select(m => $"{t.FullName}.{m.Name}"))
            .ToList();

        violations.ShouldBeEmpty("Valores financeiros usam decimal. Violações: " + string.Join("; ", violations));
    }

    [Fact]
    public void Every_domain_event_has_a_stable_name()
    {
        var unnamed = Assemblies.Production
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(FinancialApp.Domain.Common.IDomainEvent).IsAssignableFrom(t))
            .Where(t => t.GetCustomAttribute<FinancialApp.Domain.Common.DomainEventNameAttribute>() is null)
            .Select(t => t.FullName)
            .ToList();

        unnamed.ShouldBeEmpty("Eventos gravados no outbox precisam de [DomainEventName]. Sem nome: " + string.Join("; ", unnamed));
    }

    private static List<string> FindCalls(IEnumerable<Assembly> assemblies, Func<MethodReference, bool> predicate)
    {
        var violations = new List<string>();
        foreach (var assembly in assemblies)
        {
            using var module = ModuleDefinition.ReadModule(assembly.Location);
            foreach (var type in module.GetTypes())
            {
                foreach (var method in type.Methods.Where(m => m.HasBody))
                {
                    violations.AddRange(method.Body.Instructions
                        .Where(i => i.OpCode.FlowControl == FlowControl.Call && i.Operand is MethodReference called && predicate(called))
                        .Select(_ => $"{type.FullName}::{method.Name}"));
                }
            }
        }

        return violations.Distinct().ToList();
    }
}

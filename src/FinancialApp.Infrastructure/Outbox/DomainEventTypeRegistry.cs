using System.Reflection;
using System.Text.Json;
using FinancialApp.Domain.Common;

namespace FinancialApp.Infrastructure.Outbox;

/// <summary>
/// Mapeia nome estável ↔ tipo CLR dos eventos de domínio e (de)serializa o payload. Os assemblies varridos
/// são informados no registro (Domain por padrão; testes podem incluir os seus).
/// </summary>
public sealed class DomainEventTypeRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<string, Type> _byName;
    private readonly Dictionary<Type, string> _byType;

    public DomainEventTypeRegistry(IEnumerable<Assembly> assemblies)
    {
        var types = assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IDomainEvent).IsAssignableFrom(t))
            .ToList();

        var unnamed = types.Where(t => t.GetCustomAttribute<DomainEventNameAttribute>() is null).Select(t => t.FullName).ToList();
        if (unnamed.Count > 0)
        {
            throw new InvalidOperationException(
                "Eventos de domínio sem [DomainEventName]: " + string.Join(", ", unnamed));
        }

        _byType = types.ToDictionary(t => t, t => t.GetCustomAttribute<DomainEventNameAttribute>()!.Name);
        _byName = _byType.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);
    }

    public string NameOf(Type eventType) =>
        _byType.TryGetValue(eventType, out var name)
            ? name
            : throw new InvalidOperationException($"Evento {eventType.FullName} não registrado.");

    public Type? TypeOf(string name) => _byName.GetValueOrDefault(name);

    public string Serialize(IDomainEvent domainEvent) =>
        JsonSerializer.Serialize(domainEvent, domainEvent.GetType(), JsonOptions);

    public IDomainEvent? Deserialize(string name, string payload) =>
        TypeOf(name) is { } type ? (IDomainEvent?)JsonSerializer.Deserialize(payload, type, JsonOptions) : null;
}

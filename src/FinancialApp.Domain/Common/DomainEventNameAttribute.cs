namespace FinancialApp.Domain.Common;

/// <summary>
/// Nome estável e versionável de um evento de domínio (ex.: "ledger.transaction-created.v1"), gravado no outbox.
/// Desacopla mensagens persistidas do nome da classe, que pode mudar em refactors. Obrigatório em todo evento.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DomainEventNameAttribute(string name) : Attribute
{
    public string Name { get; } = Guard.NotNullOrWhiteSpace(name);
}

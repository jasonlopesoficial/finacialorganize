namespace FinancialApp.Infrastructure.Persistence;

/// <summary>Schemas PostgreSQL por módulo (docs/09-database-design.md §2).</summary>
public static class Schemas
{
    public const string Identity = "identity";
    public const string Tenancy = "tenancy";
    public const string Billing = "billing";
    public const string Ledger = "ledger";
    public const string Cards = "cards";
    public const string Planning = "planning";
    public const string Debts = "debts";
    public const string Wealth = "wealth";
    public const string Intelligence = "intelligence";
    public const string Integrations = "integrations";
    public const string Notifications = "notifications";
    public const string Audit = "audit";
    public const string Infra = "infra";
}

/// <summary>Nomes dos filtros globais. Só <see cref="SoftDelete"/> pode ser ignorado, e apenas em código allowlisted.</summary>
public static class QueryFilters
{
    public const string Tenant = "Tenant";
    public const string SoftDelete = "SoftDelete";
}

using FinancialApp.Domain.Workspaces;

namespace FinancialApp.Application.Common.Authorization;

/// <summary>
/// Permissões nomeadas por operação (docs/06-business-rules.md, matriz MVP). O código verifica permissões, nunca
/// nomes de papéis espalhados. Regras finas (ex.: Member só edita o que criou, BR-MEM-008) ficam no handler.
/// </summary>
public enum Permission
{
    /// <summary>Ver o estado da assinatura (todos os papéis, em qualquer estado da assinatura).</summary>
    SubscriptionView,
    WorkspaceView,
    TransactionsWrite,
    TransactionsDelete,
    AccountsManage,
    CategoriesManage,
    TagsManage,
    BudgetManage,
    RecurringManage,
    DebtsManage,
    SimulationsRun,
    GoalsManage,
    GoalsContribute,
    ImportsRun,
    OpenFinanceManage,
    MembersManage,
    AdminsManage,
    BillingManage,
    SettingsManage,
    DataExport,
    AuditView,
    WorkspaceDelete,
}

public static class RolePermissions
{
    private static readonly IReadOnlyDictionary<WorkspaceRole, HashSet<Permission>> Matrix = new Dictionary<WorkspaceRole, HashSet<Permission>>
    {
        [WorkspaceRole.Owner] = [.. Enum.GetValues<Permission>()],
        [WorkspaceRole.Admin] = [.. Enum.GetValues<Permission>().Except([Permission.AdminsManage, Permission.BillingManage, Permission.WorkspaceDelete])],
        [WorkspaceRole.Member] =
        [
            Permission.SubscriptionView,
            Permission.WorkspaceView,
            Permission.TransactionsWrite,
            Permission.TransactionsDelete,
            Permission.TagsManage,
            Permission.RecurringManage,
            Permission.SimulationsRun,
            Permission.GoalsContribute,
            Permission.ImportsRun,
        ],
        [WorkspaceRole.Viewer] = [Permission.SubscriptionView, Permission.WorkspaceView, Permission.SimulationsRun],
    };

    public static bool Allows(WorkspaceRole role, Permission permission) => Matrix[role].Contains(permission);
}

/// <summary>
/// O que cada nível de acesso da assinatura permite (docs/13 §5). Suspensa: só leitura, exportação e regularização.
/// Expirada ou sem assinatura: só assinatura, exportação e exclusão do espaço (LGPD; a exclusão cancela a
/// assinatura, então o dono precisa poder desistir dela mesmo sem assinatura ativa).
/// </summary>
public static class SubscriptionPermissions
{
    private static readonly HashSet<Permission> AlwaysAllowed = [Permission.SubscriptionView, Permission.BillingManage, Permission.DataExport, Permission.WorkspaceDelete];

    private static readonly HashSet<Permission> ReadOnlyAllowed =
        [.. AlwaysAllowed, Permission.WorkspaceView, Permission.SimulationsRun, Permission.AuditView, Permission.MembersManage, Permission.AdminsManage, Permission.SettingsManage];

    public static bool Allows(FinancialApp.Domain.Billing.SubscriptionAccess access, Permission permission) => access switch
    {
        FinancialApp.Domain.Billing.SubscriptionAccess.Full => true,
        FinancialApp.Domain.Billing.SubscriptionAccess.ReadOnly => ReadOnlyAllowed.Contains(permission),
        _ => AlwaysAllowed.Contains(permission),
    };
}

/// <summary>Declara que o caso de uso roda no workspace atual e exige a permissão informada.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RequiresPermissionAttribute(Permission permission) : Attribute
{
    public Permission Permission { get; } = permission;
}

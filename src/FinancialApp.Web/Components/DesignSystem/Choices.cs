using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;

namespace FinancialApp.Web.Components.DesignSystem;

/// <summary>Listas de opções reaproveitadas pelas telas (contas e categorias) no formato do <see cref="AppSelect{TValue}"/>.</summary>
public static class Choices
{
    /// <summary>Contas com a cor de cada uma; o valor é o id em texto (como nos formulários).</summary>
    public static List<SelectOption<string>> Accounts(IEnumerable<AccountView> accounts, string? group = null) =>
        [.. accounts.Select(a => new SelectOption<string>(a.Id.ToString(), a.Name, group, a.Color))];

    /// <summary>
    /// Categorias agrupadas pela principal (título do grupo); a principal também é selecionável, como "(geral)".
    /// </summary>
    public static List<SelectOption<string>> Categories(IEnumerable<CategoryNode> roots, string rootSuffix = " (geral)", Func<CategoryNode, bool>? childFilter = null)
    {
        var options = new List<SelectOption<string>>();
        foreach (var root in roots)
        {
            options.Add(new SelectOption<string>(root.Id.ToString(), root.Name + rootSuffix, root.Name, root.Color));
            foreach (var child in root.Children.Where(c => childFilter?.Invoke(c) ?? true))
            {
                options.Add(new SelectOption<string>(child.Id.ToString(), child.Name, root.Name, child.Color));
            }
        }

        return options;
    }

    /// <summary>Opção "vazia" (Todas, Nenhuma…) no topo da lista.</summary>
    public static List<SelectOption<string>> With(string emptyLabel, IEnumerable<SelectOption<string>> options) =>
        [new SelectOption<string>(string.Empty, emptyLabel), .. options];
}

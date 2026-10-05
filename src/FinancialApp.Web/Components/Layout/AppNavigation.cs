namespace FinancialApp.Web.Components.Layout;

/// <summary>Itens do menu lateral, compartilhados pelo shell interativo (MainLayout) e pelo estático (Minha conta).</summary>
public static class AppNavigation
{
    public static readonly IReadOnlyList<NavGroup> Groups =
    [
        new("Visão geral", [new("inicio", "Início", "home", true), new("diagnostico", "Diagnóstico", "compass"), new("descobertas", "Descobertas", "bulb"), new("relatorios", "Relatórios", "bars"), new("recuperacao", "Plano de recuperação", "trend"), new("saude-financeira", "Saúde financeira", "pulse"), new("patrimonio", "Patrimônio", "star")]),
        new("Dia a dia", [new("lancamentos", "Lançamentos", "list"), new("contas", "Contas", "wallet"), new("cartoes", "Cartões", "card"), new("recorrencias", "Recorrências", "repeat"), new("importar", "Importar extrato", "upload")]),
        new("Planejamento", [new("orcamento", "Orçamento", "pie"), new("fluxo-de-caixa", "Fluxo de caixa", "trend"), new("posso-comprar", "Posso comprar?", "receipt"), new("dividas", "Dívidas", "debt"), new("metas", "Metas", "target"), new("reserva", "Reserva", "shield")]),
        new("Configurações", [new("categorias", "Categorias", "tag"), new("workspace/membros", "Membros", "users"), new("assinatura", "Assinatura", "star")]),
    ];

    public static string Initial(string? name) => string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();

    public sealed record NavItem(string Href, string Label, string Icon, bool Exact = false);

    public sealed record NavGroup(string Title, IReadOnlyList<NavItem> Items);
}

using System.Globalization;
using System.Text;
using FinancialApp.Domain.Categories;
using static FinancialApp.Domain.Categories.ExpenseClass;

namespace FinancialApp.Application.Categories;

/// <summary>
/// Catálogo padrão por workspace (docs/09-database-design.md §9, FIN-034). Cada item tem chave estável
/// (<c>expense.moradia.aluguel</c>) derivada do nome original: renomear depois não quebra o vínculo e reaplicar
/// o catálogo só cria o que falta (idempotente).
/// </summary>
public static class DefaultCategories
{
    public const string BalanceAdjustmentIn = "system.balance_adjustment_in";
    public const string BalanceAdjustmentOut = "system.balance_adjustment_out";
    public const string Transfer = "system.transfer";
    public const string CardPayment = "system.card_payment";

    private sealed record Group(string Name, ExpenseClass? Class, string Color, params Sub[] Children);

    private sealed record Sub(string Name, ExpenseClass? Class = null);

    private static readonly Group[] Expenses =
    [
        new("Moradia", Essential, "#1F6F5C", new Sub("Aluguel"), new Sub("Condomínio"), new Sub("Prestação do imóvel", DebtService), new Sub("IPTU"), new Sub("Energia elétrica"), new Sub("Água e esgoto"), new Sub("Gás"), new Sub("Internet"), new Sub("Telefonia"), new Sub("Manutenção e reparos"), new Sub("Serviços domésticos", Discretionary), new Sub("Móveis e decoração", Discretionary)),
        new("Alimentação", Essential, "#EA580C", new Sub("Supermercado"), new Sub("Feira e hortifrúti"), new Sub("Padaria"), new Sub("Restaurantes", Discretionary), new Sub("Delivery", Discretionary), new Sub("Lanches e cafés", Discretionary)),
        new("Transporte", Essential, "#2563EB", new Sub("Combustível"), new Sub("Transporte público"), new Sub("Aplicativos de transporte", Discretionary), new Sub("Estacionamento", Discretionary), new Sub("Pedágio"), new Sub("Manutenção do veículo"), new Sub("Seguro do veículo"), new Sub("IPVA e licenciamento"), new Sub("Prestação do veículo", DebtService)),
        new("Saúde", Essential, "#DB2777", new Sub("Plano de saúde"), new Sub("Medicamentos"), new Sub("Consultas"), new Sub("Exames"), new Sub("Odontologia"), new Sub("Terapia"), new Sub("Academia e esportes", Discretionary)),
        new("Educação", Essential, "#7C3AED", new Sub("Mensalidade escolar"), new Sub("Faculdade e pós-graduação"), new Sub("Material escolar"), new Sub("Cursos", Discretionary), new Sub("Idiomas", Discretionary), new Sub("Livros", Discretionary)),
        new("Filhos", Essential, "#CA8A04", new Sub("Creche e babá"), new Sub("Roupas infantis"), new Sub("Atividades extracurriculares", Discretionary), new Sub("Mesada", Discretionary), new Sub("Pensão alimentícia")),
        new("Pets", Essential, "#8B5CF6", new Sub("Ração"), new Sub("Veterinário"), new Sub("Banho e tosa", Discretionary), new Sub("Acessórios", Discretionary)),
        new("Cuidados pessoais", Essential, "#EC4899", new Sub("Higiene"), new Sub("Cabeleireiro e barbearia", Discretionary), new Sub("Estética", Discretionary)),
        new("Lazer", Discretionary, "#F59E0B", new Sub("Viagens"), new Sub("Passeios"), new Sub("Cinema e shows"), new Sub("Hobbies"), new Sub("Bares")),
        new("Assinaturas", Discretionary, "#0EA5E9", new Sub("Streaming de vídeo"), new Sub("Música"), new Sub("Software e aplicativos"), new Sub("Clubes de assinatura"), new Sub("Jornais e revistas")),
        new("Compras", Discretionary, "#14B8A6", new Sub("Vestuário"), new Sub("Calçados"), new Sub("Eletrônicos"), new Sub("Utilidades domésticas"), new Sub("Presentes")),
        new("Impostos e taxas", Essential, "#64748B", new Sub("Imposto de renda"), new Sub("Tarifas bancárias"), new Sub("Anuidade de cartão", Discretionary), new Sub("Multas", Other), new Sub("Outros impostos")),
        new("Dívidas", DebtService, "#DC2626", new Sub("Empréstimos"), new Sub("Financiamentos"), new Sub("Cheque especial"), new Sub("Juros e encargos"), new Sub("Acordos e renegociações")),
        new("Investimentos", SavingsInvestment, "#16A34A", new Sub("Aportes"), new Sub("Previdência privada"), new Sub("Reserva de emergência")),
        new("Doações", Discretionary, "#A855F7", new Sub("Doações"), new Sub("Dízimo e contribuições")),
        new("Outros", Other, "#475569", new Sub("Diversos"), new Sub("Não categorizado")),
    ];

    private static readonly Group[] Incomes =
    [
        new("Salário", null, "#16A34A", new Sub("Salário"), new Sub("13º salário"), new Sub("Férias"), new Sub("Horas extras")),
        new("Trabalho autônomo", null, "#0EA5E9", new Sub("Pró-labore"), new Sub("Freelance e serviços"), new Sub("Comissões")),
        new("Bônus e PLR", null, "#7C3AED", new Sub("Bônus"), new Sub("PLR")),
        new("Benefícios", null, "#CA8A04", new Sub("Vale-alimentação e refeição"), new Sub("Auxílios")),
        new("Rendimentos", null, "#1F6F5C", new Sub("Juros e dividendos"), new Sub("Aluguéis recebidos")),
        new("Vendas", null, "#EA580C", new Sub("Venda de bens")),
        new("Reembolsos", null, "#2563EB", new Sub("Reembolsos")),
        new("Presentes recebidos", null, "#DB2777", new Sub("Presentes")),
        new("Outras receitas", null, "#475569", new Sub("Diversos")),
    ];

    /// <summary>Monta o catálogo completo (categorias, subcategorias e as de sistema) para o workspace.</summary>
    public static IReadOnlyList<Category> Build(Guid workspaceId) => BuildMissing(workspaceId, new HashSet<string>());

    /// <summary>Só o que ainda não existe (por chave). Mãe já existente é reaproveitada para as filhas que faltam.</summary>
    public static IReadOnlyList<Category> BuildMissing(Guid workspaceId, IReadOnlySet<string> existingKeys, IReadOnlyDictionary<string, Category>? existingParents = null)
    {
        var result = new List<Category>();
        Add(CategoryKind.Expense, "expense", Expenses);
        Add(CategoryKind.Income, "income", Incomes);

        AddSystem(BalanceAdjustmentIn, "Ajuste de saldo (entrada)", CategoryKind.Income, null);
        AddSystem(BalanceAdjustmentOut, "Ajuste de saldo (saída)", CategoryKind.Expense, Other);
        AddSystem(Transfer, "Transferência", CategoryKind.Expense, Other);
        AddSystem(CardPayment, "Pagamento de fatura", CategoryKind.Expense, Other);
        return result;

        void Add(CategoryKind kind, string prefix, Group[] groups)
        {
            var order = 0;
            foreach (var group in groups)
            {
                var parentKey = $"{prefix}.{Slug(group.Name)}";
                var parent = existingParents?.GetValueOrDefault(parentKey);
                if (!existingKeys.Contains(parentKey))
                {
                    parent = Category.Default(workspaceId, parentKey, group.Name, kind, group.Class, null, group.Color, order);
                    result.Add(parent);
                }

                order++;
                var childOrder = 0;
                foreach (var child in group.Children)
                {
                    var childKey = $"{parentKey}.{Slug(child.Name)}";
                    if (parent is not null && !existingKeys.Contains(childKey))
                    {
                        result.Add(Category.Default(workspaceId, childKey, child.Name, kind, child.Class ?? group.Class, parent, group.Color, childOrder));
                    }

                    childOrder++;
                }
            }
        }

        void AddSystem(string key, string name, CategoryKind kind, ExpenseClass? expenseClass)
        {
            if (!existingKeys.Contains(key))
            {
                result.Add(Category.System(workspaceId, key, name, kind, expenseClass));
            }
        }
    }

    /// <summary>"Água e esgoto" → <c>agua_e_esgoto</c>; "13º salário" → <c>13_salario</c>.</summary>
    internal static string Slug(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
            else if (builder.Length > 0 && builder[^1] != '_')
            {
                builder.Append('_');
            }
        }

        return builder.ToString().TrimEnd('_');
    }
}

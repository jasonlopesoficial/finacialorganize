# 20 — Arquitetura de IA e Assistente Financeiro

> Status: rascunho v0.1 · 2026-10-01 · Fase: **V2** (feature flag `AI`). Relacionados: [14-financial-engine](14-financial-engine.md), [11-security](11-security.md), [12-lgpd](12-lgpd.md).

## 1. Princípio central

> **A IA explica; os engines calculam.**

O LLM nunca produz um número financeiro por conta própria. Todo valor citado em uma resposta precisa existir no resultado estruturado de uma ferramenta determinística (query ou engine) executada na mesma conversa. O LLM decide **qual ferramenta chamar** e **como explicar** o resultado em pt-BR claro.

## 2. Componentes

```mermaid
flowchart LR
    U["Usuário: pergunta em linguagem natural"] --> A["AssistantService (Application)"]
    A --> P["IFinancialAssistant (porta)"]
    P --> L["Adaptador do provedor (Infrastructure): Anthropic / OpenAI / Azure OpenAI"]
    L -- "tool call" --> T["ToolRegistry (Application)"]
    T --> Q["Query handlers e Engines determinísticos"]
    Q -- "resultado estruturado + ExplanationTrace" --> T
    T --> L
    L -- "resposta em rascunho" --> G["Guardrails: validação de números e políticas"]
    G --> A
    A --> U
```

```csharp
public interface IFinancialAssistant
{
    Task<Result<AssistantReply>> AskAsync(AssistantRequest request, CancellationToken ct);
}

public sealed record AssistantRequest(Guid WorkspaceId, Guid UserId, Guid ConversationId,
    string Question, string Locale = "pt-BR");

public sealed record AssistantReply(string Text, IReadOnlyList<ToolInvocation> ToolsUsed,
    IReadOnlyList<CitedFigure> Figures, IReadOnlyList<string> Assumptions, string ModelId);

public sealed record CitedFigure(string Label, decimal Value, string SourceTool, string JsonPath);

// Porta de baixo nível, implementada por provedor
public interface ILlmClient
{
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct);  // suporta tool calling
}
```

- `ILlmClient` isola o provedor; `IFinancialAssistant` contém o laço de orquestração (pergunta → tool calls → resposta → guardrails) e não depende do provedor.
- Provedor/modelo configurados por ambiente (`Ai:Provider`, `Ai:Model`), chaves via secret manager. Modelos e SDKs: consultar documentação oficial do provedor no momento da implementação (**NEEDS VALIDATION**; não fixar IDs de modelo neste documento).
- Tools são **somente leitura** na V2. Ações que alteram dados (criar meta, registrar despesa) exigem confirmação explícita na UI e passam pelos handlers normais (V2+).

## 3. Ferramentas (ToolRegistry)

Cada ferramenta é um wrapper fino sobre um query handler/engine existente, com schema JSON de entrada restrito, executada **sempre** no `WorkspaceId` do contexto autenticado (o LLM não escolhe workspace) e respeitando o papel do usuário (Viewer só lê o que já poderia ver).

| Pergunta (§27) | Ferramenta(s) | Engine/handler |
|---|---|---|
| "Quanto gastei com alimentação?" | `get_spending_by_category(period, category)` | Query de relatórios |
| "Por que minha fatura aumentou?" | `get_card_invoice_comparison(card, months)` | Query de faturas + diferença por categoria/parcelas novas |
| "Quanto posso economizar este mês?" | `get_cashflow_projection(horizon=month)`, `get_budget_status(month)` | CashFlowEngine, BudgetEngine |
| "Quando termino minhas dívidas?" | `get_active_debt_plan()` ou `simulate_debt_plan(strategy, budget)` | DebtEngine |
| "Onde estou gastando mais?" | `get_top_categories(period, n)` | Query de relatórios |
| "Quanto preciso economizar para viajar?" | `get_goal_requirement(goal)` ou `simulate_goal(target, date)` | GoalEngine |
| "Como estará minha situação daqui seis meses?" | `get_cashflow_projection(horizon=6m)`, `get_health_indicators()` | CashFlowEngine, FinancialHealthEngine |

## 4. Guardrails

1. **Sem cálculo do LLM:** o prompt de sistema proíbe aritmética; se a pergunta exige um número não disponível, o modelo deve chamar uma ferramenta ou dizer que não tem o dado.
2. **Validação de números citados:** toda resposta é analisada; cada valor monetário/percentual/data no texto deve corresponder (após normalização de formato pt-BR) a um `CitedFigure` presente nos resultados das ferramentas. Divergência → resposta descartada e substituída por resposta-modelo determinística com os dados da ferramenta + log de incidente (sem conteúdo financeiro no log; apenas IDs e contagem).
3. **Sem recomendação de produto:** recusa recomendar investimentos, instituições, produtos de crédito específicos; responde com explicações educacionais e simulações. Texto de recusa padronizado. **NEEDS LEGAL VALIDATION** (CVM).
4. **Sem promessas:** linguagem de projeção ("se as premissas se mantiverem"), premissas exibidas.
5. **Injeção de prompt:** descrições de transações e notas são dados do usuário e chegam ao modelo **delimitadas** como dados; ferramentas não aceitam instruções vindas desses campos; tools só leitura limitam o impacto.
6. **Escopo:** perguntas fora de finanças do workspace → resposta curta de escopo.

## 5. Privacidade e LGPD

- **Opt-in por workspace** (Owner/Admin habilita) e aviso claro de que dados agregados são enviados a um subprocessador. Subprocessadores listados em [12-lgpd](12-lgpd.md).
- **Minimização:** ferramentas retornam agregados e apenas os campos necessários; nunca enviar e-mail, CPF, nomes de membros, tokens, dados de cartão. Descrições de transações só quando a pergunta exige (ex.: "qual foi o maior gasto").
- **Sem treinamento:** usar apenas provedores/planos cujos termos garantam não usar os dados para treinamento e com retenção limitada — **NEEDS VALIDATION** dos termos contratuais vigentes de cada provedor.
- **Retenção:** histórico de conversa no nosso banco por 90 dias (configurável), excluível pelo usuário; incluído em `ExportMyData` e removido em `DeleteMyAccount`.
- Região de processamento do provedor e transferência internacional de dados (LGPD arts. 33–36): **NEEDS LEGAL VALIDATION**.

## 6. Custos e limites

- Limite de mensagens por workspace/mês no plano padrão (proposta inicial: 100), rate limit por usuário (ex.: 10/min), tamanho máximo de pergunta e de resposta.
- Registro de consumo de tokens por workspace (`ai_usage`) para custo e anti-abuso, sem conteúdo.
- Cache de respostas **não** é usado (dados mudam e respostas são personalizadas); cache de prompt do provedor quando disponível (**NEEDS VALIDATION** por provedor).
- Viabilidade com preço de R$ 19,90: limite e modelo escolhidos com base em custo medido em piloto (risco em 29-risk-register).

## 7. Avaliação

- **Eval set** versionado (`tests/FinancialApp.AiEvals/`, executado fora do CI padrão): ≥ 100 perguntas em pt-BR sobre workspaces sintéticos (fixtures de 23-testing-strategy), com a ferramenta esperada e os números esperados.
- Métricas: precisão de seleção de ferramenta, taxa de números validados (meta 100% — divergência bloqueia release), taxa de recusa correta para pedidos de recomendação de produto, resistência a injeção (descrições maliciosas nos dados).
- Regressão obrigatória ao trocar provedor, modelo ou prompt de sistema.

## 8. Feature flag e rollout

`AI` (Microsoft.FeatureManagement) por ambiente e por workspace; rollout: interno → beta opt-in → geral. Kill switch global. Falha do provedor → mensagem amigável e degradação para as telas normais (o produto funciona integralmente sem IA).

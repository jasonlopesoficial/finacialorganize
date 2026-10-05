# 18 — Saúde Financeira, Fases, Plano de Recuperação, Insights e Categorização

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: [14-financial-engine](14-financial-engine.md), [15-debt-engine](15-debt-engine.md), [16-cashflow-engine](16-cashflow-engine.md), [17-budget-engine](17-budget-engine.md).
> Engines: `FinancialHealthEngine`, `FinancialStageClassifier`, `RecoveryPlanEngine`, `FinancialInsightEngine`, `TransactionCategorizationEngine`.

**Princípio:** não existe "número mágico". Cada indicador tem fórmula, dados, janela, faixas, explicação e ações. O score consolidado é opcional, transparente e versionado.

> **Faixas de classificação:** as faixas abaixo são **referências educacionais de mercado propostas pelo produto** e estão marcadas **NEEDS VALIDATION** (revisão por especialista em educação financeira). Não são normas regulatórias.

## 1. Definições de base

| Termo | Definição | Fonte |
|---|---|---|
| Renda mensal (`Income`) | Soma das receitas por competência no mês, excluindo transferências, estornos e resgates de investimento | `transactions` tipo Income |
| Renda média | Média dos **3 últimos meses fechados** (mínimo 1; com menos de 3, usa os disponíveis e marca `LOW_HISTORY`) | |
| Despesas (`Expenses`) | Despesas por competência, incluindo parcelas de dívidas registradas como despesa; excluindo pagamento de fatura e transferências | |
| Despesas essenciais | Despesas em categorias marcadas `Essential` (moradia, alimentação básica, saúde, educação, transporte essencial, impostos — padrão editável) | categoria |
| Serviço da dívida mensal | Soma das parcelas/mínimos mensais das dívidas ativas + parcelas mensais de compras parceladas no cartão | `debts`, parcelas |
| Saldo de dívidas | Soma de `CurrentBalance` das dívidas ativas | `debts` |
| Reserva | Saldo das contas e metas marcadas como "Reserva de emergência" | contas/metas |
| Limite usado do cartão | Faturas em aberto + parcelas futuras já lançadas | cartões |

Janela: indicadores de **fluxo** usam a média dos 3 meses fechados; indicadores de **estoque** usam a posição em `AsOf`; indicadores **prospectivos** usam o mês corrente projetado pelo CashFlowEngine.

## 2. Indicadores

| Indicador | Fórmula | Janela | Faixas (NEEDS VALIDATION) | Pergunta |
|---|---|---|---|---|
| `SavingsRate` | `(Income − Expenses) / Income` | 3 meses fechados | ≥ 20% Excelente · 10–20% Bom · 0–10% Atenção · < 0 Crítico | Estou avançando? |
| `CashFlowMargin` | `(Entradas previstas − Saídas previstas) / Entradas previstas` do mês corrente | Mês corrente projetado | ≥ 10% Bom · 0–10% Atenção · < 0 Crítico | O que acontecerá? |
| `DebtToIncome` | `Saldo de dívidas / (Renda média × 12)` | Estoque em AsOf | ≤ 35% Bom · 35–100% Atenção · > 100% Crítico. Exibido também **sem financiamento imobiliário** | Onde estou? |
| `DebtServiceRatio` | `Serviço da dívida mensal / Renda média` | AsOf | ≤ 15% Bom · 15–30% Atenção · > 30% Crítico | Para onde vai meu dinheiro? |
| `EssentialExpenseRatio` | `Despesas essenciais / Income` | 3 meses fechados | ≤ 50% Bom · 50–70% Atenção · > 70% Crítico | Para onde vai? |
| `EmergencyFundCoverage` | `Reserva / DEM` (em meses), onde DEM = despesa essencial mensal conforme BR-RES-001..003 (classes `Essential` + `DebtService`, média de 6 meses completos) | Estoque + 3 meses | ≥ 6 Excelente · 3–6 Bom · 1–3 Atenção · < 1 Crítico | Estou protegido? |
| `CreditCardUtilization` | `Limite usado / Limite total` (todos os cartões) | AsOf | ≤ 30% Bom · 30–70% Atenção · > 70% Crítico | Onde estou? |
| `BudgetAdherence` | `1 − Σ max(0, Actual − Planned) / Σ Planned` (mês fechado, itens de categoria-mãe; mínimo 0) | Último mês fechado | ≥ 95% Bom · 85–95% Atenção · < 85% Crítico | Estou avançando? |

Cada indicador retorna:

```csharp
public sealed record HealthIndicator(
    HealthIndicatorCode Code, decimal? Value, HealthClassification Classification,
    string ExplanationKey,                      // texto localizável com placeholders
    IReadOnlyDictionary<string, decimal> Inputs,// números usados (para "como calculamos")
    IReadOnlyList<string> SuggestedActionKeys,
    bool HasSufficientData);
public enum HealthClassification { Excellent, Good, Attention, Critical, InsufficientData }
```

- Renda = 0 → indicadores com divisão pela renda ficam `InsufficientData` (nunca "infinito").
- Limite total = 0 → `CreditCardUtilization` não se aplica (sem cartão).
- **Histórico:** o snapshot mensal (`financial_snapshots`, tipo `Monthly`) guarda os 8 valores, permitindo gráfico de evolução por indicador.
- **Implementação (T-201, 2026-10-04):** `FinancialHealthEngine` 1.0; meses considerados são os fechados com algum lançamento (o mês anterior ao cadastro não puxa a média para baixo); "Sobra prevista no mês" = lançamentos do mês por competência + recorrências e parcelas de dívidas ainda não lançadas; a reserva usa a meta "Reserva de emergência" (aportes ou saldo da conta vinculada, T-202) e, sem ela, o valor informado no diagnóstico. Job diário grava um fechamento por mês, com data no último dia do mês fechado.

Ações possíveis (catálogo inicial): `SavingsRate` crítico → revisar categorias não essenciais e assinaturas; `DebtServiceRatio` crítico → abrir Planejador de Dívidas / avaliar renegociação; `CreditCardUtilization` alto → reduzir compras parceladas novas; `EmergencyFundCoverage` baixo → criar meta de reserva; `BudgetAdherence` baixo → ajustar orçamento à realidade (sugestão por mediana).

### 2.1 Detecção de "fluxo comprometido"

Sinal composto `FLOW_COMMITTED` (usado no Dashboard e no Plano de Recuperação): `(Despesas essenciais + Serviço da dívida + Fatura do cartão, excluídos os itens da fatura já contados como essenciais ou como parcelas de dívida) / Renda ≥ 90%`.

Fixture: renda 5.000; essenciais 3.000; cartão 1.200; empréstimo 700 → comprometido 4.900 / 5.000 = **98%** → `FLOW_COMMITTED`. Margem livre de **100,00 (2%)** → `CashFlowMargin` **Atenção**; `EssentialExpenseRatio` 60% Atenção; `DebtServiceRatio` 14% Bom (o problema está no cartão e nas essenciais, não no empréstimo — a explicação deve dizer isso).

## 3. Diagnóstico inicial v0 (MVP)

Gerado ao fim do onboarding com dados **declarados** (renda, despesas fixas estimadas, dívidas, cartões, reserva), marcados como `DeclaredData` (menor confiança). Quatro indicadores, **sem score**:

1. `CashFlowMargin` (renda declarada − despesas declaradas − parcelas declaradas);
2. `DebtServiceRatio`;
3. `CreditCardUtilization` (se informou limite e fatura atual);
4. `EmergencyFundCoverage`.

Saída: classificação de cada um, `FinancialStage` provisório, as **3 prioridades** sugeridas (ordem do Plano de Recuperação) e o aviso "Diagnóstico baseado nas informações declaradas; ficará mais preciso à medida que você registrar suas movimentações". Persistido em `financial_snapshots` (tipo `Diagnostic`).

## 4. Score consolidado (opcional, V1) — `health-score/1.0`

- Cada indicador é convertido em nota 0–100 por **interpolação linear** entre pontos-âncora; fora dos extremos, satura.
- Score = média ponderada das notas dos indicadores com dados suficientes; pesos renormalizados sobre os disponíveis. Exige ≥ 6 indicadores; caso contrário, não exibe score.
- A UI mostra o score **com a decomposição** (contribuição de cada indicador) e link para esta metodologia.

| Indicador | Peso | Âncoras (valor → nota) |
|---|---|---|
| CashFlowMargin | 20 | −10% → 0 · 0% → 40 · 10% → 75 · 20% → 100 |
| SavingsRate | 15 | −10% → 0 · 0% → 40 · 10% → 70 · 20% → 100 |
| DebtServiceRatio | 15 | 50% → 0 · 30% → 40 · 15% → 75 · 0% → 100 |
| EmergencyFundCoverage | 15 | 0 → 0 · 1 → 40 · 3 → 70 · 6 → 100 |
| CreditCardUtilization | 10 | 100% → 0 · 70% → 30 · 30% → 80 · 0% → 100 |
| DebtToIncome | 10 | 200% → 0 · 100% → 30 · 35% → 75 · 0% → 100 |
| EssentialExpenseRatio | 10 | 90% → 0 · 70% → 40 · 50% → 80 · 30% → 100 |
| BudgetAdherence | 5 | 70% → 0 · 85% → 50 · 95% → 85 · 100% → 100 |

Exemplo de interpolação: `CashFlowMargin` = 2% → entre 0% (40) e 10% (75): 40 + (2/10)·35 = **47**.

Mudança de pesos/âncoras = nova versão Major (`health-score/2.0`), com changelog e aviso ao usuário; snapshots antigos mantêm a versão original.

## 5. Fases da jornada (`FinancialStageClassifier`)

Esta é a **definição canônica** das fases (o resumo em [00-vision](00-vision.md) §5 aponta para cá). Enum `FinancialStage` com valores 0–7. A fase atual é a **mais alta cujo critério de entrada é atendido, desde que todas as anteriores também sejam** (avaliação em ordem; para na primeira não atendida).

| # | `FinancialStage` | Nome na UI | Critério de entrada (todas as condições) |
|---|---|---|---|
| 0 | `Unorganized` | Começando a organizar | Estado inicial; vale enquanto o critério da fase 1 não for atendido |
| 1 | `Organized` | Organizado | ≥ 1 conta ativa **e** renda registrada **e** despesas recorrentes essenciais cadastradas **e** cartões cadastrados (se houver) **e** ≥ 30 dias de lançamentos ou mês corrente coberto |
| 2 | `PositiveCashFlow` | Fluxo positivo | `CashFlowMargin` ≥ 0 em 2 dos últimos 3 meses fechados **e** projeção de 90 dias sem `FutureCashDeficit` |
| 3 | `DebtFree` | Sem dívidas caras | Nenhuma dívida em atraso **e** nenhuma dívida "cara" (rotativo, cheque especial ou taxa ≥ 3% a.m. — limiar configurável, NEEDS VALIDATION) **e** `DebtServiceRatio` ≤ 30%. Dívidas marcadas como "aceitáveis de longo prazo" (ex.: financiamento imobiliário em dia) não impedem a fase |
| 4 | `EmergencyFundBuilt` | Reserva construída | `EmergencyFundCoverage` ≥ meta do usuário (3/6/9/12 meses; padrão 6) |
| 5 | `GoalsInProgress` | Metas | ≥ 1 meta ativa com contribuição em dia nos últimos 3 meses |
| 6 | `WealthBuilding` | Patrimônio | `SavingsRate` ≥ 10% em 6 meses **e** patrimônio líquido positivo e crescente em ≥ 4 dos últimos 6 snapshots |
| 7 | `FinancialIndependence` | Independência financeira | Renda passiva estimada ≥ despesas totais médias (V2+; depende de módulo de investimentos) |

Regras: limiares versionados em `StageRulesVersion`; histerese de 2 avaliações mensais consecutivas para regredir; o rótulo da fase nunca é depreciativo.

A experiência do Dashboard muda com a fase: fases 0–2, ou fase < 3 com dívidas caras/em atraso → bloco **Plano de Recuperação** em destaque; fases 4+ → metas e patrimônio em destaque.

## 6. Plano de Recuperação Financeira (`RecoveryPlanEngine`, V1)

Etapas com objetivo, ações (geradas a partir de regras determinísticas), prazo estimado (por engines), progresso (0–100%) e critério de conclusão objetivo.

| Etapa | Objetivo | Ações típicas | Prazo estimado por | Progresso | Concluída quando |
|---|---|---|---|---|---|
| 1. Estabilizar fluxo | Parar de acumular atrasos | Listar contas vencidas; priorizar essenciais (moradia, energia, água); contatar credores | Nº de contas vencidas | contas vencidas regularizadas / total | 0 contas vencidas **e** sem déficit projetado nos próximos 30 dias |
| 2. Eliminar déficit mensal | Renda ≥ despesas | Cortes em não essenciais (por categoria, com valores reais); revisar assinaturas; orçamento | CashFlowEngine | déficit atual / déficit inicial | `SavingsRate` ≥ 0 em 2 meses consecutivos |
| 3. Reserva mínima | Colchão para imprevistos | Meta "Reserva mínima" = 1 mês de despesas essenciais | GoalEngine (falta / contribuição) | reserva / alvo | Cobertura ≥ 1 mês |
| 4. Eliminar dívidas caras | Quitar juros altos | Planejador de dívidas (Avalanche sugerido como padrão da etapa); renegociação | DebtEngine | saldo quitado / saldo inicial das dívidas caras | Nenhuma dívida com taxa ≥ 3% a.m. (limiar configurável; NEEDS VALIDATION) |
| 5. Eliminar demais dívidas | Liberar renda | Continuar plano; manter mínimos dos financiamentos aceitáveis | DebtEngine | idem | Sem dívidas exceto as aceitáveis |
| 6. Reserva completa | Segurança | Meta de reserva 3/6/9/12 meses | GoalEngine | reserva / alvo | Cobertura ≥ meta escolhida |
| 7. Construir patrimônio | Crescimento | Metas de longo prazo; taxa de poupança | GoalEngine / NetWorth | `SavingsRate` / 10% | `SavingsRate` ≥ 10% e patrimônio crescente (fase 6) |

Regras:
- Etapas já satisfeitas no diagnóstico iniciam como concluídas.
- Recalculado mensalmente e a cada evento relevante (`DebtPaidOff`, `GoalCompleted`); histórico preservado (versionado).
- Toda ação mostra o número que a justifica ("Delivery: 640,00/mês em média nos últimos 3 meses").
- Linguagem: "sugestão", "simulação", "se mantiver". Proibido citar produtos financeiros, instituições ou rentabilidade prometida. Premissas sempre visíveis. **NEEDS LEGAL VALIDATION** (CVM/regulação de recomendação).

## 7. FinancialInsightEngine (V1/V2)

Regras gerais:
- Um insight é gerado por **regra determinística** sobre agregados; os placeholders do texto só aceitam valores do resultado calculado (validação por tipo; nenhum texto livre de LLM).
- Dados mínimos por regra; sem dados suficientes, a regra não dispara.
- **Deduplicação/cooldown:** chave `(workspace, rule_code, subject, period)`; cooldown padrão de 30 dias por chave; usuário pode dispensar ("não mostrar novamente para esta categoria").
- Prioridade: `Critical` (déficit futuro) > `Attention` > `Info` > `Positive`. No Dashboard, no máximo 3 insights visíveis.

| Código | Regra de disparo | Dados mínimos | Texto-modelo |
|---|---|---|---|
| `CATEGORY_SPEND_UP` | Gasto do último mês fechado na categoria ≥ 125% da média dos 3 meses anteriores **e** diferença ≥ R$ 100 | 4 meses | "Seus gastos com {category} aumentaram {pct}% ({current} contra média de {average})." |
| `SUBSCRIPTIONS_COUNT` | ≥ 5 recorrências ativas em categorias de assinatura | recorrências | "Você possui {count} assinaturas recorrentes, somando {total} por mês." |
| `SUBSCRIPTIONS_STALE` | Mesmo nome normalizado cobrado em ≥ 6 meses diferentes (janela de 7), valor idêntico (até 1 centavo) e cobrança nos últimos 45 dias **(implementado, T-302)** | 6 meses | "{count} assinaturas são cobradas há pelo menos 6 meses com o mesmo valor, somando {total} por mês. Vale revisar se você ainda as utiliza." |
| `WEEKEND_SPEND_UP` | Média diária de gastos em sábados e domingos das últimas 4 semanas ≥ 120% da média das 12 semanas anteriores **e** ≥ R$ 20 a mais por dia; pela data do gasto, sem compras parceladas **(implementado, T-302)** | 16 semanas de histórico, gastos em ≥ 4 fins de semana anteriores e ≥ 2 dias recentes | "Seu gasto médio nos fins de semana aumentou {pct}% nas últimas 4 semanas: {recent} por dia, contra {prior} nas 12 semanas anteriores." |
| `CARD_INVOICE_INCOME_RATIO` | Última fatura fechada de cada cartão ativo (fechada nos últimos 31 dias) / renda média dos até 3 últimos meses fechados com receita ≥ 30%; link para as faturas do cartão **(implementado, T-302)** | 1 fatura + renda | "Sua fatura do {card} fechou em {total} e representa {pct}% da renda média mensal ({income})." |
| `ABOVE_6M_AVERAGE` | Gasto acumulado do mês até o dia D ≥ 115% da média do acumulado até o mesmo dia (limitado ao fim de meses curtos) nos 6 meses anteriores **e** diferença ≥ R$ 100, a partir do dia 7; pela data do gasto **(implementado, T-302)** | 6 meses | "Até hoje você gastou {current}, {pct}% acima da média dos últimos 6 meses para este período do mês ({average})." |
| `FUTURE_DEFICIT` | CashFlowEngine detecta déficit no horizonte de 60 dias | projeção | "Você poderá ter déficit de {amount} em {date}, causado por {event}." |
| `BUDGET_REPEATEDLY_EXCEEDED` | Mesmo item estourado em 3 meses seguidos | 3 orçamentos | "{category} ultrapassou o orçamento nos últimos 3 meses. Considere ajustar o valor planejado ou os gastos." |
| `GOAL_BEHIND` | Data projetada da meta > data alvo | meta com contribuições | "No ritmo atual, a meta {goal} seria atingida em {projected}, após a data alvo {target}." |
| `POSITIVE_STREAK` | `SavingsRate` > 0 em 3 meses seguidos | 3 meses | "Você fechou os últimos 3 meses com saldo positivo." |

## 8. TransactionCategorizationEngine (V1, importação)

### 8.1 Normalização de merchant (`MerchantNormalizer`)

1. Maiúsculas e remoção de acentos;
2. Remoção de prefixos de adquirentes/subadquirentes configuráveis (lista curada no código, **NEEDS VALIDATION** com amostras reais de extratos/OFX);
3. Remoção de sequências numéricas longas, datas, códigos de autorização e sufixos de parcela ("PARC 03/10");
4. Remoção de sufixo de cidade/UF quando reconhecido;
5. Colapso de espaços. Ex.: `"IFOOD *RESTAURANTE 1234 SAO PAULO"` → `"IFOOD RESTAURANTE"`.

A normalização é versionada (`merchant-normalizer/1.x`) e testada com tabela de exemplos.

### 8.2 Ordem de decisão

| Ordem | Fonte | Confiança | Observação |
|---|---|---|---|
| 1 | Regras do workspace (`categorization_rules`): igualdade de merchant normalizado > "contém" | 1,00 | Criadas pelo usuário ou por correção aceita |
| 2 | Histórico do workspace: categoria mais frequente para o merchant nos últimos 12 meses, ≥ 2 ocorrências e ≥ 80% de consistência | 0,80–0,95 | Proporcional à consistência |
| 3 | Dicionário global curado (UBER → Transporte, IFOOD → Alimentação, NETFLIX → Assinaturas) | 0,70 | Mantido pelo produto; **nunca** aprende com dados de outros workspaces (privacidade/tenant isolation) |
| 4 | Nenhuma | 0 | "Sem categoria" para revisão |

- Aplicação automática somente com confiança ≥ 0,90; abaixo disso, vira sugestão na tela de revisão da importação (nunca importar sem revisão quando houver ambiguidade).
- Saída inclui `Reason` ("Regra criada por você em 12/09", "8 de 9 lançamentos anteriores").
- **Correção do usuário:** ao recategorizar, a UI oferece "Aplicar sempre para {merchant}?" → cria regra (opcional) e opcionalmente recategoriza lançamentos anteriores (com confirmação e audit log).
- Extensão futura: `ITransactionCategorizer` com implementação ML/IA como **sugestão adicional** de menor prioridade que regras do usuário.

## 9. Testes

Fixtures de [23-testing-strategy](23-testing-strategy.md): fluxo comprometido (98%), interpolação de score, faixas nos limites exatos (ex.: 30,00% → classificação definida e testada; regra: limites inferiores inclusivos na faixa melhor), renda zero, classificador de fase, plano de recuperação com etapas já concluídas, cooldown de insights, normalização de merchant.

# 00 — Visão do Produto

> Status: rascunho v0.1 · 2026-10-01 · Fonte de verdade de decisões: `CLAUDE.md` e ADRs.

## 1. Declaração de visão

> **Ser o GPS financeiro de pessoas e famílias brasileiras**: mostrar onde estão, para onde o dinheiro está indo, o que vai acontecer e qual caminho seguir. E acompanhar essa evolução ao longo de anos.

O produto não é mais um aplicativo para "anotar gastos". É um **sistema de apoio à decisão financeira** (*Financial Decision Support System*). Ele transforma dados em entendimento, entendimento em previsão, previsão em plano e plano em ação monitorada.

```mermaid
flowchart LR
    D["DATA<br/>registros, importações"] --> U["UNDERSTANDING<br/>categorias, indicadores"]
    U --> F["FORECAST<br/>fluxo de caixa projetado"]
    F --> P["PLAN<br/>dívidas, reserva, metas"]
    P --> A["ACTION<br/>tarefas e decisões"]
    A --> M["MONITORING<br/>progresso, alertas"]
    M --> J["ADJUSTMENT<br/>replanejamento"]
    J --> D
```

## 2. A metáfora do GPS

| GPS | Produto |
|---|---|
| "Você está aqui" | Diagnóstico: saldo consolidado, patrimônio líquido, indicadores de saúde |
| Destino | Objetivos: sair das dívidas, reserva, metas, patrimônio |
| Rota | Plano de recuperação / plano de dívidas / contribuições de metas |
| Previsão de chegada | Data estimada sem dívidas, data de atingimento da meta |
| "Trânsito à frente" | Déficit futuro previsto no fluxo de caixa ("seu saldo poderá ficar negativo em 18/12") |
| Recalculando rota | Simulações ("e se eu tiver R$ 500 extras?", "posso comprar?") |

## 3. Os quatro tempos

| Tempo | Pergunta | Capacidades |
|---|---|---|
| **PASSADO** | O que aconteceu? | Transações, categorias, relatórios, evolução de gastos e patrimônio, insights comparativos |
| **PRESENTE** | Como estou agora? | Saldos, faturas abertas, contas a pagar, orçamento do mês, indicadores de saúde |
| **FUTURO** | O que vai acontecer? | `CashFlowEngine` (30/60/90 dias, 6/12 meses), parcelas futuras, recorrências, previsão de fechamento do mês |
| **AÇÃO** | O que faço? | Plano de recuperação, estratégias de quitação, metas, "Posso comprar?", recomendações explicadas |

## 4. Perguntas fundamentais

Toda funcionalidade deve responder pelo menos uma destas perguntas. Se não responder, sua necessidade deve ser questionada.

1. Onde meu dinheiro está?
2. Para onde meu dinheiro está indo?
3. O que acontecerá com meu dinheiro?
4. Como posso melhorar minha situação?
5. Estou avançando?

## 5. Jornada de fases do usuário — `FinancialStage`

A experiência se adapta à fase financeira do workspace. A fase é **calculada de forma determinística** pelo `FinancialHealthEngine` a partir de indicadores (ver `18-financial-health.md`), nunca escolhida por IA. O usuário pode ver por que está em cada fase ("como chegamos nisso?").

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Unorganized
    Unorganized --> Organized
    Organized --> PositiveCashFlow
    PositiveCashFlow --> DebtFree
    DebtFree --> EmergencyFundBuilt
    EmergencyFundBuilt --> GoalsInProgress
    GoalsInProgress --> WealthBuilding
    WealthBuilding --> FinancialIndependence
    PositiveCashFlow --> Organized: déficit recorrente
    DebtFree --> PositiveCashFlow: nova dívida cara
```

### 5.1 Definição das fases

> Resumo. A **definição canônica** (critérios exatos e versionamento) está em [18-financial-health.md §5](18-financial-health.md).

| # | `FinancialStage` | Nome na UI | Critério de entrada (todas as condições) |
|---|---|---|---|
| 0 | `Unorganized` | Desorganizado | Onboarding concluído **e** dados insuficientes: menos de 1 conta ativa, ou renda não registrada, ou menos de 30 dias de histórico/projeção confiável |
| 1 | `Organized` | Organizado | Ao menos 1 conta + renda registrada + despesas recorrentes essenciais cadastradas + cartões cadastrados (se houver); dados cobrindo o mês corrente |
| 2 | `PositiveCashFlow` | Fluxo positivo | `CashFlowMargin` ≥ 0 em 2 dos últimos 3 meses fechados **e** projeção de 90 dias sem `FutureCashDeficit` |
| 3 | `DebtFree` | Sem dívidas caras | Nenhuma dívida em atraso **e** nenhuma dívida com custo acima do limiar "cara" (proposta: rotativo, cheque especial ou taxa ≥ 3% a.m.) **e** `DebtServiceRatio` ≤ 30% |
| 4 | `EmergencyFundBuilt` | Reserva construída | `EmergencyFundCoverage` ≥ meta escolhida (3/6/9/12 meses de despesas essenciais) |
| 5 | `GoalsInProgress` | Metas | Reserva atingida e ao menos 1 meta ativa com contribuição em dia |
| 6 | `WealthBuilding` | Patrimônio | `SavingsRate` ≥ 10% em 6 meses e patrimônio líquido positivo e crescente |
| 7 | `FinancialIndependence` | Independência financeira | Renda passiva estimada ≥ despesas totais médias (V2+; exige módulo de investimentos) |

Notas:
- Limiares são **parâmetros versionados** (`StageRulesVersion`), não constantes no código. Valores acima são propostas a calibrar com dados reais.
- **Histerese**: para regredir de fase, a condição de saída deve persistir por 2 avaliações consecutivas (mensais), evitando oscilação.
- "Sem dívidas" não exige zerar financiamento imobiliário ou de veículo em dia e com custo baixo; exige ausência de dívidas caras ou em atraso.
- O usuário nunca é rotulado de forma depreciativa. Na UI, "Desorganizado" aparece como **"Começando a organizar"**.

### 5.2 Como a experiência se adapta

| Fase | Foco do dashboard | Ação principal sugerida | Tom |
|---|---|---|---|
| Unorganized | Checklist de primeiro acesso | Completar cadastro de contas, renda e despesas | Acolhedor, passo a passo |
| Organized (com déficit) | **Modo recuperação**: déficit, contas a vencer, plano | Eliminar déficit, cortar não essenciais | Calmo, sem culpa, concreto |
| PositiveCashFlow com dívidas | Plano de quitação, data livre de dívidas | Aplicar sobra na estratégia escolhida | Motivador |
| DebtFree | Reserva de emergência | Direcionar valor das parcelas liberadas para a reserva | Celebração discreta |
| EmergencyFundBuilt | Metas | Definir metas com contribuição mensal | Planejamento |
| GoalsInProgress / WealthBuilding | Patrimônio líquido, taxa de poupança | Manter consistência, revisar alocação | Acompanhamento |

## 6. Princípios de produto

1. **Decisão antes de registro.** Cada tela termina em "o que posso fazer?".
2. **Progressive disclosure.** Primeiro "o que preciso saber", depois "por que aconteceu", depois "o que posso fazer".
3. **Explicabilidade.** Todo número projetado oferece "Como chegamos nesse resultado?", com a decomposição do cálculo.
4. **Determinismo.** Cálculos são reproduzíveis, testáveis e versionados. A IA explica, nunca calcula.
5. **Nunca inventar.** Insights só a partir de dados reais do workspace; ausência de dados é dita claramente.
6. **Sem promessas.** Projeções são estimativas com premissas declaradas, não garantias.
7. **Sem culpa.** Linguagem respeitosa com quem está endividado; foco no próximo passo.
8. **Simplicidade premium.** Poucas informações por tela, bem hierarquizadas; nada de dashboard poluído.
9. **Privacidade por padrão.** Coletar o mínimo; o usuário controla exportação, exclusão e consentimentos.
10. **Família de verdade.** Cada pessoa com seu login; registrar quem lançou e de quem é a responsabilidade.

## 7. Não-objetivos

- Não ser banco, carteira digital, meio de pagamento ou corretora.
- Não recomendar produtos financeiros específicos (ex.: "invista no fundo X") nem prometer resultados. **NEEDS LEGAL VALIDATION** quanto aos limites de orientação (CVM/BACEN).
- Não fazer *scraping* de internet banking nem armazenar credenciais bancárias.
- Não oferecer contabilidade empresarial, emissão de notas ou gestão de MEI no escopo inicial.
- Não suportar multi-moeda no MVP.
- Não lançar aplicativo mobile nativo na primeira fase (web responsiva, PWA futuro).
- Não usar gamificação infantil (pontos, avatares, ranking social).

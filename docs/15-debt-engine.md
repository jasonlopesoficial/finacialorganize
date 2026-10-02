# 15 — Motor de Dívidas (DebtEngine)

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: [14-financial-engine](14-financial-engine.md), [16-cashflow-engine](16-cashflow-engine.md), [18-financial-health](18-financial-health.md), ADR-008.
> Fase: **MVP** = cadastro de dívidas + Avalanche × Snowball com aporte extra mensal (ver ANALYSIS C2). **V1** = Liberação de fluxo, Personalizada, aportes pontuais, plano salvo e acompanhamento.

> **Aviso regulatório.** O DebtEngine produz **simulações educacionais** com base nos dados informados pelo usuário e em premissas explícitas. Não é recomendação financeira, não garante resultado e não indica produto financeiro de nenhuma instituição. Texto final do aviso: **NEEDS LEGAL VALIDATION**.

## 1. Modelagem de dívidas

### 1.1 Tipos (`DebtType`)

| Tipo | Natureza típica | Modelo de cálculo padrão |
|---|---|---|
| `CreditCard` | Rotativo ou parcelamento de fatura | Saldo rotativo com juros mensais; mínimo informado |
| `PersonalLoan` | Empréstimo pessoal | Parcela fixa (Price) |
| `Financing` | Veículo/imóvel | Price ou SAC (informado) |
| `Overdraft` | Cheque especial | Saldo rotativo com juros mensais |
| `PayrollLoan` | Consignado | Parcela fixa (Price) |
| `PersonalDebt` | Dívida com pessoa física | Sem juros por padrão; parcela informada |
| `TaxDebt` | Dívida tributária/parcelamento fiscal | Parcela informada; juros informados ou zero (*Selic/indexadores fora do escopo v1*) |
| `Other` | Outras | Saldo rotativo genérico |

### 1.2 Dados (`Debt` — agregado, ver 08-domain-model)

| Campo | Tipo | Observação |
|---|---|---|
| `Creditor` | texto | Nome livre; não é vinculado a cadastro oficial |
| `CurrentBalance` | `Money` | Saldo devedor informado/atualizado pelo usuário (fonte de verdade da simulação) |
| `InterestRate` | `decimal` (fração) + `RatePeriod` (`Monthly`/`Yearly`) | Armazenado como informado; engine converte para mensal |
| `Cet` | `decimal?` + período | Custo Efetivo Total, quando disponível; apenas exibido/comparado |
| `AmortizationSystem` | `Price`, `Sac`, `Revolving`, `None` | Define a parcela mínima projetada |
| `InstallmentAmount` / `MinimumPayment` | `Money` | Parcela contratada ou pagamento mínimo |
| `RemainingInstallments` | `int?` | Para Price/SAC |
| `DueDay` | `int` (1–31) | Dia de vencimento |
| `AllowsPrepayment` | `bool` | Antecipação permitida (padrão: `true` — art. 52 §2º CDC prevê liquidação antecipada com redução proporcional de juros; **NEEDS LEGAL VALIDATION** da redação) |
| `Notes` | texto | |

**Derivados (não persistidos, ANALYSIS C6):** `IsOverdue` e `DaysOverdue` são calculados a partir do vencimento e dos `DebtPayment` registrados. Override manual explícito permitido (`ManualOverdueDays`) para dívidas cujo histórico o usuário não registrou.

### 1.3 Conversão de taxas

Sempre **capitalização composta**:

- Anual → mensal: `i_m = (1 + i_a)^(1/12) − 1`. Ex.: 12% a.a. → 0,9489% a.m.
- Mensal → anual: `i_a = (1 + i_m)^12 − 1`. Ex.: 1,8% a.m. → 23,87% a.a.; 4,5% a.m. → 69,59% a.a.; 9% a.m. → 181,27% a.a.

Exibir sempre as duas formas para dar dimensão do custo. `decimal` com potência fracionária: usar `Math.Pow` em `double` **apenas** para a conversão de taxa, com resultado convertido para `decimal` e arredondado a 8 casas (precisão de `numeric(12,8)`); nenhum valor monetário passa por `double`. Teste de arquitetura permite essa exceção somente em `RateConverter`.

**CET:** quando informado, o engine **não** o usa para juros (o CET inclui tarifas/seguros e não é uma taxa de juros pura); é usado para ordenar dívidas no Avalanche quando o usuário escolhe "ordenar por CET" e para exibição.

### 1.4 Sistemas de amortização

**Price (parcela fixa):** `PMT = P · i / (1 − (1 + i)^−n)`.
Ex.: R$ 4.000,00, 4,5% a.m., 12 meses → PMT = **R$ 438,66**.

| Mês | Juros | Amortização | Saldo |
|---|---|---|---|
| 1 | 180,00 | 258,66 | 3.741,34 |
| 2 | 168,36 | 270,30 | 3.471,04 |
| 3 | 156,20 | 282,46 | 3.188,58 |

**SAC (amortização constante):** `A = P / n`; parcela_k = `A + saldo_(k−1) · i`.
Ex.: mesmo empréstimo → A = 333,33; 1ª parcela 513,33; 2ª parcela 498,33. Diferença de centavos da amortização vai para a última parcela (para zerar o saldo).

**Rotativo (`Revolving`):** juros sobre o saldo; pagamento = mínimo informado. Na ausência de mínimo, o engine exige que o usuário informe um valor (não inventamos percentuais de mínimo de emissores).

**Limites regulatórios conhecidos** (apenas como avisos, não alteram o cálculo v1):
- Cheque especial com teto de juros de 8% a.m. (Resolução CMN 4.765/2019) — **NEEDS VALIDATION** de vigência.
- Rotativo do cartão com encargos limitados a 100% do valor original (Lei 14.690/2023) — **NEEDS VALIDATION**; v1 apenas sinaliza `REVOLVING_CAP_MAY_APPLY` quando os juros acumulados simulados excedem o principal.

## 2. Algoritmo de simulação (mês a mês)

Entrada:

```csharp
public sealed record DebtPlanInput(Guid WorkspaceId, DateOnly AsOf, string Currency,
    IReadOnlyList<DebtSnapshot> Debts,
    decimal MonthlyDebtBudget,                       // total destinado a dívidas por mês (inclui mínimos)
    DebtStrategyKind Strategy,
    IReadOnlyList<Guid>? CustomOrder,                // estratégia Personalizada
    IReadOnlyList<LumpSumContribution> LumpSums,     // aportes pontuais
    int MaxMonths = 600) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record DebtSnapshot(Guid DebtId, string Name, DebtType Type, decimal Balance,
    decimal MonthlyRate, decimal MinimumPayment, decimal? Cet, AmortizationSystem System,
    int? RemainingInstallments, bool AllowsPrepayment);

public sealed record LumpSumContribution(DateOnly Month, decimal Amount, string Label);
public enum DebtStrategyKind { MinimumOnly, Avalanche, Snowball, CashFlowRelease, Custom }
```

Para cada mês `m = 1..MaxMonths`, enquanto houver saldo:

1. **Juros:** para cada dívida com saldo > 0, `juros = round(saldo · i_m, 2)`; `saldo += juros`.
2. **Mínimos:** paga `min(mínimo, saldo)` em todas as dívidas ativas.
3. **Disponível extra:** `extra = orçamento_mensal + aportes_pontuais(m) − soma_dos_mínimos_pagos`.
4. **Alocação do extra:** percorre as dívidas na **ordem da estratégia**, pagando `min(extra, saldo)` até esgotar o extra. Dívidas com `AllowsPrepayment = false` são puladas na alocação do extra (recebem só o mínimo).
5. **Rolagem ("snowball rollover"):** como o orçamento mensal é fixo, o mínimo de uma dívida quitada é automaticamente redirecionado para a próxima da fila no mês seguinte. Na estratégia `MinimumOnly` não há rolagem (o valor liberado volta ao fluxo do usuário).
6. **Registro:** linha de cronograma (mês, dívida, saldo inicial, juros, pagamento, saldo final) e eventos (`DebtPaidOff`).

Simplificações documentadas (premissas do resultado):

- Juros mensais simples sobre o saldo de abertura do mês (não diários, sem IOF, multa ou mora).
- Pré-pagamento em Price/SAC é tratado como **amortização extraordinária com redução de prazo**; a parcela contratada permanece.
- Taxas constantes durante toda a simulação.
- Pagamentos ocorrem no vencimento de cada mês; não modelamos o dia exato.

### 2.1 Validações e casos-limite

| Caso | Tratamento |
|---|---|
| `orçamento < soma dos mínimos` | Resultado com `Critical` `BUDGET_BELOW_MINIMUMS`. Não há rateio proporcional: os mínimos são pagos na ordem da estratégia até esgotar o orçamento e a tela mostra quais ficam descobertos. O plano de recuperação sugere renegociação. |
| Mínimo ≤ juros do mês (`saldo · i ≥ mínimo`) | Dívida **nunca quita** apenas com o mínimo: `Critical` `DEBT_NEVER_PAID_OFF` com o valor mínimo necessário para amortizar (`saldo · i + 0,01`). |
| Atinge `MaxMonths` (600) com saldo | Interrompe; `Critical` `HORIZON_EXCEEDED`. Nunca laço infinito. |
| Saldo residual < R$ 0,01 após arredondamentos | Zera e quita. |
| Dívida sem juros (`PersonalDebt`) | Avalanche a posiciona por último entre taxas iguais; desempate por menor saldo. |
| Empates | Desempate determinístico: critério da estratégia → menor saldo → `DebtId` (ordem estável). |
| Aporte pontual maior que todas as dívidas | Excedente retorna como `UnallocatedAmount` (sugestão: reserva). |

## 3. Estratégias

| Estratégia | Ordem de prioridade do extra | Para quem faz sentido |
|---|---|---|
| **Avalanche** | Maior taxa mensal efetiva (ou CET, se escolhido) primeiro | Minimiza juros totais |
| **Snowball** | Menor saldo primeiro | Vitórias rápidas, motivação |
| **Liberação de fluxo** (`CashFlowRelease`) | Maior razão `MinimumPayment / Balance` primeiro — cada real pago libera mais parcela mensal | Quem está com fluxo apertado e precisa liberar parcela rapidamente |
| **Personalizada** | Ordem definida pelo usuário (`CustomOrder`); dívidas não listadas seguem Avalanche | Prioridades não financeiras (ex.: dívida com familiar) |
| `MinimumOnly` | Nenhuma (só mínimos) | Linha de base para medir economia |

Critério da Liberação de fluxo: alternativas consideradas foram "menor parcela" (libera pouco fluxo) e "maior parcela" (pode exigir muito capital). A razão parcela/saldo maximiza o fluxo liberado por real investido e é a escolha da v1.

## 4. Saídas

```csharp
public sealed record DebtPlanResult(
    DebtStrategyKind Strategy,
    int MonthsToDebtFree,
    DateOnly? DebtFreeMonth,                 // null se não quita no horizonte
    decimal TotalPaid,
    decimal TotalInterest,
    decimal InterestSavedVsMinimum,          // vs. MinimumOnly com os mesmos dados
    int MonthsSavedVsMinimum,
    decimal UnallocatedAmount,
    IReadOnlyList<DebtPayoffEvent> Payoffs,  // dívida, mês de quitação, parcela liberada
    IReadOnlyList<DebtScheduleLine> Schedule);

public sealed record DebtComparison(IReadOnlyList<DebtPlanResult> Scenarios, DebtStrategyKind LowestInterest,
    DebtStrategyKind FirstPayoffSoonest);
```

O engine sempre calcula `MinimumOnly` como linha de base e as estratégias pedidas, e a UI exibe a comparação lado a lado (`SfGrid` + `SfChart` de saldo total por mês). Não existe "estratégia certa": a tela mostra trade-offs.

## 5. Exemplo numérico completo (valores calculados)

Premissas: início da simulação em **outubro/2026** (mês 1). Renda líquida 8.000,00; despesas 5.000,00; disponível 3.000,00. No cenário principal o usuário destina **1.500,00/mês às dívidas** e mantém 1.500,00 para reserva mínima e imprevistos (etapas 2–3 do plano de recuperação). Dívidas totalizando **15.000,00**:

| Dívida | Saldo | Taxa a.m. | Taxa a.a. equiv. | Mínimo/parcela |
|---|---|---|---|---|
| D1 Cartão (parcelamento de fatura) | 3.000,00 | 9,0% | 181,27% | 350,00 |
| D2 Cheque especial | 2.000,00 | 7,5% | 138,18% | 200,00 |
| D3 Empréstimo pessoal | 4.000,00 | 4,5% | 69,59% | 420,00 |
| D4 Consignado | 6.000,00 | 1,8% | 23,87% | 300,00 |
| **Total** | **15.000,00** | | | **1.270,00** |

Ordem de prioridade: Avalanche D1 → D2 → D3 → D4; Snowball D2 → D1 → D3 → D4; Liberação de fluxo (razão mínimo/saldo: D1 0,117; D3 0,105; D2 0,100; D4 0,050) D1 → D3 → D2 → D4.

### 5.1 Comparação com 1.500,00/mês

| Estratégia | Meses | Livre de dívidas | Total pago | Juros | Economia vs. mínimos |
|---|---|---|---|---|---|
| Só mínimos (sem rolagem) | 26 | nov/2028 | 22.677,26 | 7.677,26 | — |
| **Avalanche** | 14 | nov/2027 | 19.765,76 | **4.765,76** | **2.911,50** |
| Liberação de fluxo | 14 | nov/2027 | 19.836,46 | 4.836,46 | 2.840,80 |
| Snowball | 14 | nov/2027 | 19.956,43 | 4.956,43 | 2.720,83 |

Mês de quitação de cada dívida:

| Estratégia | D1 | D2 | D3 | D4 |
|---|---|---|---|---|
| Só mínimos | mar/2028 (18) | mai/2028 (20) | out/2027 (13) | nov/2028 (26) |
| Avalanche | mai/2027 (8) | jul/2027 (10) | ago/2027 (11) | nov/2027 (14) |
| Snowball | jul/2027 (10) | mar/2027 (6) | ago/2027 (11) | nov/2027 (14) |
| Liberação de fluxo | mai/2027 (8) | ago/2027 (11) | jul/2027 (10) | nov/2027 (14) |

Leitura: o Avalanche economiza **190,67** a mais que o Snowball; o Snowball entrega a primeira quitação dois meses antes (março/2027). A decisão é do usuário.

Cronograma de saldos (Avalanche, saldo ao fim do mês):

| Mês | D1 | D2 | D3 | D4 | Pago no mês |
|---|---|---|---|---|---|
| 1 out/26 | 2.690,00 | 1.950,00 | 3.760,00 | 5.808,00 | 1.500,00 |
| 2 nov/26 | 2.352,10 | 1.896,25 | 3.509,20 | 5.612,54 | 1.500,00 |
| 3 dez/26 | 1.983,79 | 1.838,47 | 3.247,11 | 5.413,57 | 1.500,00 |
| 8 mai/27 | 0,00 | 1.058,88 | 1.748,80 | 4.363,67 | 1.500,00 |
| 10 jul/27 | 0,00 | 0,00 | 656,01 | 3.916,78 | 1.500,00 |
| 13 out/27 | 0,00 | 0,00 | 0,00 | 261,06 | 1.500,00 |
| 14 nov/27 | 0,00 | 0,00 | 0,00 | 0,00 | 265,76 |

Conferência do mês 1 (D1): juros 3.000 × 9% = 270,00 → saldo 3.270,00; mínimo 350,00 → 2.920,00; extra = 1.500 − 1.270 = 230,00 → **2.690,00**.

### 5.2 "Tenho R$ 500 extras por mês" (orçamento 2.000,00)

| Estratégia | Meses | Livre de dívidas | Juros |
|---|---|---|---|
| Avalanche | 10 | jul/2027 | 3.005,58 |
| Snowball | 10 | jul/2027 | 3.106,16 |
| Liberação de fluxo | 10 | jul/2027 | 3.119,64 |

Os 500,00 extras antecipam a quitação em 4 meses e reduzem os juros do Avalanche em 1.760,18.

### 5.3 "Receberei R$ 5.000 de bônus em dezembro" (orçamento 1.500,00 + aporte em dez/2026)

| Estratégia | Meses | Livre de dívidas | Juros |
|---|---|---|---|
| Avalanche | 9 | jun/2027 | 2.502,48 |
| Snowball | 9 | jun/2027 | 2.515,30 |
| Liberação de fluxo | 9 | jun/2027 | 2.597,19 |

### 5.4 Usando todo o disponível (3.000,00/mês)

Avalanche: 6 meses, juros 1.891,70 · Snowball: 6 meses, 1.940,42 · Liberação de fluxo: 6 meses, 1.974,30. A UI deve mostrar que comprometer 100% do disponível elimina a margem para imprevistos (alerta `NO_SAFETY_MARGIN`) — escolha consciente do usuário.

> Os valores acima são reproduzidos pelo fixture `Scenario_8000_5000_15000` ([23-testing-strategy](23-testing-strategy.md)) e devem ser os resultados esperados do teste.

## 6. Debt Planning Flow

```mermaid
flowchart TD
    A["Usuário abre Planejar dívidas"] --> B{"Há dívidas cadastradas?"}
    B -- Não --> B1["Empty state: cadastrar dívidas"] --> A
    B -- Sim --> C["Revisar saldos, taxas e mínimos"]
    C --> D{"Dados completos?"}
    D -- Não --> D1["Solicitar taxa ou mínimo faltante"] --> C
    D -- Sim --> E["Sugerir orçamento mensal para dívidas a partir do fluxo de caixa"]
    E --> F["Usuário ajusta orçamento, aportes extras e bônus"]
    F --> G["DebtEngine simula MinimumOnly e estratégias"]
    G --> H{"Avisos críticos?"}
    H -- "Orçamento abaixo dos mínimos ou dívida que nunca quita" --> H1["Mostrar alerta e sugerir renegociação no Plano de Recuperação"]
    H -- Não --> I["Comparar cenários lado a lado"]
    H1 --> I
    I --> J["Usuário escolhe estratégia"]
    J --> K["Salvar DebtPlan com engine_version e input_hash"]
    K --> L["Gerar metas mensais e eventos no fluxo de caixa"]
    L --> M["Acompanhamento mensal: real vs plano"]
    M --> N{"Desvio relevante?"}
    N -- Sim --> F
    N -- Não --> M
```

## 7. Acompanhamento (V1)

- `DebtPlan` salvo gera, para cada mês, o pagamento planejado por dívida; `DebtPayment` registrados pelo usuário são comparados com o plano.
- Desvio > 10% do planejado no mês ou saldo informado divergente do projetado em mais de 5% → sugestão de recalcular (o plano antigo é preservado; o novo recebe nova versão).
- Eventos de domínio: `DebtCreated`, `DebtPaymentRegistered`, `DebtPaidOff` (gamificação discreta: marco "dívida quitada").

## 8. Testes mínimos

Ver [23-testing-strategy](23-testing-strategy.md): exemplo 5.1–5.4 exato; invariantes (total pago = principal + juros; saldos nunca negativos; Avalanche ≤ Snowball em juros totais quando não há mínimos binding diferentes — *propriedade verificada, não garantida em todos os casos; usar como teste de cenário, não de propriedade*); `DEBT_NEVER_PAID_OFF`; teto de 600 meses; empates determinísticos.

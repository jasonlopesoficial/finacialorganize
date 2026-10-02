# 16 — Motor de Fluxo de Caixa (CashFlowEngine) e "Posso comprar?"

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: [14-financial-engine](14-financial-engine.md), [15-debt-engine](15-debt-engine.md), [17-budget-engine](17-budget-engine.md).
> Fase: **MVP** = projeção diária 30/60/90 dias com saldo, recorrências, parcelas, faturas e pendentes + detecção de déficit. **V1** = 6 e 12 meses, cenários de renda variável, metas, plano de dívidas e simulador "Posso comprar?".

Responde à pergunta: **"O que acontecerá com meu dinheiro?"**

## 1. Escopo e regime

- O fluxo de caixa usa **datas de caixa** (quando o dinheiro sai/entra da conta), não competência. Uma compra no cartão impacta o caixa no **vencimento da fatura**.
- Considera apenas contas com `IncludeInCashFlow = true` (padrão: conta corrente, conta digital, carteira, dinheiro; poupança e conta investimento são opcionais por conta).
- Horizontes: 30, 60, 90 dias (granularidade diária) e 6, 12 meses (granularidade mensal, com mínimo diário do mês calculado internamente). Teto técnico: 400 dias.

## 2. Input

```csharp
public sealed record CashFlowInput(Guid WorkspaceId, DateOnly AsOf, string Currency,
    DateOnly HorizonEnd,
    decimal OpeningBalance,                         // soma dos saldos das contas incluídas em AsOf
    IReadOnlyList<CashFlowEvent> Events,            // já expandidos pelo Application (recorrências, parcelas, faturas)
    CashFlowScenario Scenario = CashFlowScenario.Base,
    decimal SafetyThreshold = 0m) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record CashFlowEvent(
    DateOnly Date,
    decimal Amount,                                 // positivo; Direction define o sinal
    CashFlowDirection Direction,                    // Inflow | Outflow
    CashFlowEventKind Kind,
    string Description,
    Guid? SourceId,                                 // transação, recorrência, fatura, dívida, meta
    Certainty Certainty);                           // Confirmed | Expected | Estimated

public enum CashFlowEventKind { Salary, OtherIncome, PendingTransaction, RecurringBill, CardInvoice,
    LoanInstallment, DebtPayment, GoalContribution, SimulatedPurchase }
public enum Certainty { Confirmed, Expected, Estimated }
public enum CashFlowScenario { Base, Optimistic, Pessimistic }
```

Montagem pelo Application (`CashFlowInputBuilder`):

| Evento | Origem | Regra |
|---|---|---|
| Saldo inicial | `accounts` + transações `Paid` até `AsOf` | Por conta incluída |
| Transações futuras pendentes | `transactions` `Pending` com data ≥ `AsOf` e não ligadas a cartão | `Confirmed` |
| Pendentes vencidas (overdue) | `Pending` com data < `AsOf` | Lançadas em `AsOf` (assumindo pagamento hoje) com aviso `OVERDUE_ASSUMED_TODAY` |
| Recorrências | `RecurrenceEngine` na janela | Ignora ocorrências já materializadas como transação (sem duplicar) |
| Salário/receitas recorrentes | recorrências de receita | `Expected`; renda variável → `Estimated` (ver §5) |
| Faturas de cartão | faturas abertas/fechadas + parcelas futuras + recorrências no cartão | Um evento por fatura, no vencimento, com valor = soma dos itens da fatura |
| Parcelas de empréstimos/dívidas | `debts` (parcela/mínimo no `DueDay`) | Se houver `DebtPlan` ativo, usa o pagamento planejado |
| Contribuições de metas | metas com contribuição mensal e conta de origem | `Expected`; opcional ("Incluir metas na projeção") |

**Sem dupla contagem:** compras no cartão entram **apenas** via fatura; pagamento de fatura e transferências entre contas incluídas não geram evento; transferência para conta não incluída (ex.: investimento) gera saída.

## 3. Algoritmo

1. Ordena eventos por `(Date, OrdemNoDia, Amount desc, SourceId)`.
2. **Ordem no mesmo dia** (premissa conservadora configurável): entradas `Confirmed`/`Expected` primeiro, depois saídas, e por último entradas `Estimated`. Justificativa: salário fixo geralmente cai cedo; renda variável não deve "salvar" o dia na projeção.
3. Saldo corrente acumulado evento a evento; ponto da série diária = saldo de fechamento do dia.
4. Para granularidade mensal: saldo de fechamento do mês, total de entradas, total de saídas e **mínimo diário do mês**.
5. **Detecção de déficit** (`FutureCashDeficit`): primeiro dia em que o saldo de fechamento < `SafetyThreshold` (padrão 0). Registra: data, saldo, evento causador (o último evento de saída do dia que cruzou o limiar), menor saldo do período e data, e duração (dias até voltar ≥ limiar ou fim do horizonte).
6. `ExplanationTrace` agrupada por tipo de evento até a data consultada.

```csharp
public sealed record CashFlowProjection(
    IReadOnlyList<DailyBalance> Daily,
    IReadOnlyList<MonthlyCashFlow> Monthly,
    IReadOnlyList<FutureCashDeficit> Deficits,
    decimal LowestBalance, DateOnly LowestBalanceDate,
    decimal ProjectedEndOfMonthBalance);           // "Previsão de fechamento do mês" do Dashboard

public sealed record FutureCashDeficit(DateOnly StartDate, decimal BalanceAtStart, CashFlowEvent TriggerEvent,
    decimal LowestBalance, DateOnly LowestBalanceDate, DateOnly? RecoveryDate);
```

## 4. Exemplo numérico

`AsOf` = 20/11/2026; saldo nas contas = **2.150,00**. Cartão com fechamento dia 3 e vencimento dia 10.

| Data | Evento | Valor | Saldo |
|---|---|---|---|
| 20/11 | Saldo inicial | | 2.150,00 |
| 25/11 | Internet (recorrente) | −120,00 | 2.030,00 |
| 30/11 | Energia (recorrente, estimada) | −280,00 | 1.750,00 |
| 05/12 | Salário | +5.000,00 | 6.750,00 |
| 05/12 | Aluguel | −1.800,00 | 4.950,00 |
| 10/12 | Fatura do cartão | −2.300,00 | 2.650,00 |
| 15/12 | Parcela do empréstimo | −700,00 | 1.950,00 |
| 15/12 | Escola | −1.100,00 | 850,00 |
| 18/12 | Seguro do carro (anual) | −1.250,00 | **−400,00** |

Mensagem: **"Seu saldo poderá ficar negativo em 18/12 (−R$ 400,00). O evento que provoca isso é o seguro do carro (R$ 1.250,00)."**

Explicação exibida:

```
Saldo atual ...................................  2.150,00
+ Receitas previstas (salário 05/12) ..........  5.000,00
− Contas previstas (internet, energia,
  aluguel, escola, seguro) ....................  4.550,00
− Faturas (vencimento 10/12) ..................  2.300,00
− Parcelas (empréstimo 15/12) .................    700,00
= Saldo projetado em 18/12 ....................   −400,00
Premissas: salário cai em 05/12; energia estimada pela média de 3 meses.
```

Ações sugeridas (determinísticas, sem promessa): antecipar/renegociar a data do seguro, parcelar o seguro, reduzir gastos variáveis do cartão antes do fechamento de 03/12, usar reserva.

## 5. Cenários para renda variável

Para rendas marcadas como variáveis ou mistas (onboarding), com pelo menos 3 meses de histórico:

| Cenário | Valor da renda variável no mês |
|---|---|
| Base | Mediana dos últimos 6 meses (ou dos disponíveis, mínimo 3) |
| Pessimista | Percentil 25 do mesmo período (com 3 meses: o menor valor) |
| Otimista | Percentil 75 (com 3 meses: o maior valor) |

Despesas variáveis estimadas (ex.: energia) usam média dos últimos 3 meses nos três cenários. Sem histórico suficiente: apenas cenário Base com valor informado no onboarding e `Assumption` `VARIABLE_INCOME_DECLARED`. Percentil calculado por interpolação linear (método "R-7"), documentado no teste.

## 6. Simulador "Posso comprar?" (`PurchaseSimulator`, V1)

Entrada: descrição, valor total, forma de pagamento (`Cash` à vista em conta, `CreditCard` com nº de parcelas e cartão, `Financing` com taxa e prazo), data prevista e categoria.

Saída: **comparação base × com compra** — nunca "sim" ou "não". Composição:

| Dimensão | Engine usado | Métrica |
|---|---|---|
| Fluxo futuro | CashFlowEngine | menor saldo, novos déficits, datas e eventos causadores |
| Orçamento | BudgetEngine | % do orçamento da categoria nos meses afetados |
| Comprometimento de renda | FinancialHealthEngine (`DebtServiceRatio` + parcelas de cartão) | antes × depois |
| Metas | GoalEngine | atraso estimado na data das metas com contribuição mensal |
| Plano de dívidas | DebtEngine | mudança na data de quitação se o orçamento de dívidas for reduzido |

Exemplo (continuação do §4): notebook de **5.000,00 em 10x de 500,00** no cartão, comprado em 22/11/2026 (antes do fechamento de 03/12).

- Parcelas nas faturas com vencimento de 10/12/2026 a 10/09/2027.
- **Fluxo:** a fatura de 10/12 passa a 2.800,00; o déficit de 18/12 aumenta de −400,00 para **−900,00**.
- **Comprometimento da renda** (renda 5.000,00; empréstimo 700,00 + parcelas de cartão existentes 400,00): de **22%** para **32%** por 10 meses.
- **Orçamento** (competência de cada parcela = mês da fatura — ver nota): categoria "Eletrônicos" com 300,00 planejados passa a 167% de uso em cada mês afetado.
- **Metas:** se a meta "Viagem" depende da margem mensal, a data projetada é recalculada e o atraso exibido.
- **Alternativa mostrada:** comprar em janeiro, após o seguro, elimina o agravamento do déficit de dezembro (o cálculo é refeito com a data alternativa, não estimado).

Nota de regra de negócio: a competência de cada parcela de compra parcelada no cartão é o mês da fatura correspondente (impacto no orçamento distribuído). Compra à vista mantém a competência da data da compra. **A confirmar em `06-business-rules.md`.**

## 7. Diagrama

```mermaid
flowchart LR
    A["Saldos das contas incluídas"] --> E["CashFlowInputBuilder"]
    B["Transações pendentes"] --> E
    C["RecurrenceEngine: ocorrências"] --> E
    D["InstallmentEngine e faturas"] --> E
    F["Dívidas e DebtPlan ativo"] --> E
    G["Metas com contribuição"] --> E
    E --> H["CashFlowEngine"]
    H --> I["Série diária e mensal"]
    H --> J["FutureCashDeficit com evento causador"]
    H --> K["ExplanationTrace"]
    I --> L["Dashboard: previsão de fechamento do mês"]
    J --> M["Notificação: saldo futuro negativo"]
```

## 8. Desempenho

Cálculo em memória, O(n log n) no número de eventos (tipicamente < 500 em 12 meses). Sem cache no MVP; recalculado por requisição. Se necessário, cache por `(WorkspaceId, AsOf, versão dos dados)` invalidado por eventos de domínio de transações — só com medição que justifique.

## 9. Testes

Exemplo do §4 e §6 exatos; ordem no mesmo dia; não duplicar recorrência materializada; compra no cartão só via fatura; transferência entre contas incluídas neutra; overdue lançado em `AsOf`; percentis da renda variável; horizonte de 400 dias.

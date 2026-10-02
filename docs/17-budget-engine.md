# 17 — Motor de Orçamento (BudgetEngine)

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: [14-financial-engine](14-financial-engine.md), [16-cashflow-engine](16-cashflow-engine.md), [18-financial-health](18-financial-health.md).
> Fase: **MVP** = orçamento mensal por categoria, planejado/realizado/restante/%, alertas. **V1** = subcategorias, sugestão a partir do histórico, aderência no FinancialHealth.

Responde: **"Para onde meu dinheiro está indo?"** e **"Estou avançando?"**

## 1. Conceitos

- `Budget`: um por workspace **por mês de competência** (`Month` = primeiro dia do mês, `DateOnly`). Pode ser copiado do mês anterior.
- `BudgetItem`: valor planejado para uma **categoria** ou **subcategoria** de despesa. Regra de unicidade: um item por `(BudgetId, CategoryId)`.
- Hierarquia: se houver item na categoria-mãe **e** nas subcategorias, o realizado da mãe inclui tudo (mãe + filhas) e os itens das filhas são sub-limites informativos. A soma planejada das filhas pode ser ≤ ao planejado da mãe; se for maior, aviso `SUBITEMS_EXCEED_PARENT`.
- Total do orçamento = soma dos itens de categorias-mãe (sem somar filhas duas vezes).

## 2. O que conta como "realizado"

| Transação | Conta? | Regime |
|---|---|---|
| Despesa em conta, `Paid` ou `Pending` | Sim (ambas: o orçamento mede compromisso, não só caixa) | Competência (`CompetenceDate`) |
| Compra no cartão à vista | Sim | Competência = data da compra |
| Parcela de compra no cartão | Sim, cada parcela no mês da sua fatura | Ver nota em 16-cashflow-engine §6 (a confirmar em 06-business-rules) |
| Pagamento de fatura | **Não** (movimentação, evita dupla contagem) | — |
| Transferência entre contas | Não | — |
| Receita | Não (orçamento de despesas); receitas aparecem só como referência de renda do mês | — |
| `Canceled` ou excluída | Não | — |
| Estorno/reembolso na mesma categoria | Reduz o realizado (valor líquido, mínimo 0 por item) | Competência do estorno |

Transações divididas (split) contam cada parte na sua categoria.

## 3. Cálculos

Para cada item: `Planned`, `Actual`, `Remaining = Planned − Actual` (pode ser negativo = estourado), `UsedPercent = Actual / Planned` (Planned = 0 → `null` e status `Unplanned` se Actual > 0).

Projeção de fechamento do mês (opcional, V1): `ProjectedActual = Actual + despesas pendentes/recorrentes ainda previstas no mês para a categoria`. Não extrapolamos linearmente por dias (geraria números enganosos em categorias com gastos concentrados).

Gastos em categorias **sem item** aparecem no grupo "Fora do orçamento".

```csharp
public sealed record BudgetInput(Guid WorkspaceId, DateOnly AsOf, string Currency, DateOnly Month,
    IReadOnlyList<BudgetItemSnapshot> Items, IReadOnlyList<CategoryNode> Categories,
    IReadOnlyList<BudgetTransaction> Transactions, IReadOnlyList<BudgetAlertSent> AlertsAlreadySent)
    : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record BudgetItemStatus(Guid CategoryId, decimal Planned, decimal Actual, decimal Remaining,
    decimal? UsedPercent, BudgetItemState State, decimal? ProjectedActual);

public enum BudgetItemState { OnTrack, Attention, Warning, Critical, Exceeded, Unplanned }
```

## 4. Alertas 70/80/90/100%

| Limiar | Estado | Canal padrão |
|---|---|---|
| ≥ 70% | `Attention` | In-app |
| ≥ 80% | `Warning` | In-app |
| ≥ 90% | `Critical` | In-app + e-mail (se preferência ativa) |
| ≥ 100% | `Exceeded` | In-app + e-mail (se preferência ativa) |

Regras:
- **Deduplicação:** no máximo **um alerta por (item, limiar, mês)**. Chave única `budget_alerts (workspace_id, budget_item_id, month, threshold)`.
- Se um lançamento faz o uso saltar de 60% para 95%, dispara **apenas o maior limiar** atingido (90%) e registra os inferiores como "suprimidos" para não dispararem depois.
- Se o uso cair abaixo do limiar (estorno) e subir de novo no mesmo mês, **não** dispara outra vez.
- O engine é puro: recebe `AlertsAlreadySent` e devolve `AlertsToSend`; quem grava e notifica é o handler (via outbox → `BudgetLimitReached`).
- Limiares configuráveis por workspace no futuro; v1 fixa os quatro.
- Alertas só para meses correntes (não para meses passados editados retroativamente).

## 5. Sugestão de orçamento inicial (V1)

- Para cada categoria de despesa com gasto em pelo menos 2 dos últimos 3 meses fechados: sugestão = **mediana dos 3 últimos meses** (meses sem gasto contam como 0), arredondada para cima ao múltiplo de R$ 10.
- Exemplo: Alimentação 1.180,00 / 1.320,00 / 1.050,00 → mediana 1.180,00 → sugestão **1.180,00**. Delivery 0 / 210,00 / 340,00 → mediana 210,00 → **210,00**.
- Menos de 3 meses de histórico: sem sugestão automática; usar valores do onboarding ou preenchimento manual.
- A sugestão é sempre editável e mostra a origem ("mediana de ago–out").

## 6. Referência educacional 50/30/20

Exibida apenas como **referência** (não como regra nem meta automática): 50% necessidades, 30% desejos, 20% poupança/quitação de dívidas, sobre a renda líquida. Exige que categorias tenham a classificação `Essential`/`NonEssential` (campo da categoria, editável). Texto de apoio deixa claro que é uma heurística popular e que a realidade de cada família varia. Não é usada no cálculo de saúde financeira.

## 7. Exemplo

Mês 11/2026, `AsOf` = 20/11:

| Categoria | Planejado | Realizado | Restante | % | Estado |
|---|---|---|---|---|---|
| Alimentação | 1.200,00 | 1.020,00 | 180,00 | 85,0% | Warning (alerta 80% enviado) |
| Transporte | 700,00 | 455,00 | 245,00 | 65,0% | OnTrack |
| Lazer | 500,00 | 530,00 | −30,00 | 106,0% | Exceeded |
| **Total** | **2.400,00** | **2.005,00** | **395,00** | **83,5%** | |

Explicação do item Lazer: "Planejado 500,00 − realizado 530,00 (8 lançamentos; maior: show 180,00 em 14/11) = −30,00".

## 8. Testes

Hierarquia mãe/filhas sem dupla contagem; pagamento de fatura ignorado; parcelas por mês de fatura; estorno; salto de limiar (60% → 95% gera só 90%); não reenvio após queda e nova subida; Planned = 0; mediana com meses zerados.

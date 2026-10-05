# 10 — Projeto da API REST

> API HTTP versionada que expõe os **mesmos handlers da Application** usados pelo Blazor (in-process). No MVP, o consumidor principal da UI é o próprio Blazor Interactive Server, que **não** passa pela API; a API existe para PWA/mobile futuro, integrações, testes de contrato e automação.
> Implementação: Minimal APIs agrupadas por módulo (`MapGroup`), OpenAPI nativo (`Microsoft.AspNetCore.OpenApi`), versionamento por segmento de URL.

## 1. Convenções

| Tema | Convenção |
|---|---|
| Base | `/api/v1` |
| Escopo de tenant | `/api/v1/workspaces/{workspaceId}/...` para todo recurso financeiro (decisão C7 de `ANALYSIS.md`). |
| Recursos do usuário | `/api/v1/me/...` (perfil, workspaces, notificações, privacidade). |
| Nomes | Substantivos no plural, `kebab-case` (`credit-cards`, `debt-plans`). |
| JSON | `camelCase`; enums como **string** `camelCase`; nulos omitidos na resposta. |
| Dinheiro | Objeto `{ "amount": "1234.5600", "currency": "BRL" }` com `amount` como **string decimal** (evita perda de precisão em clientes JavaScript). Entrada aceita string ou número; servidor converte para `decimal`. |
| Datas | `DateOnly` → `"2026-10-01"`; instantes → ISO 8601 UTC `"2026-10-01T13:45:00Z"`. Competência → `"2026-10"`. |
| IDs | UUID v7 em string. |
| Taxas | `{ "rate": "0.02990000", "period": "monthly" }`. |
| Idioma | `Accept-Language` (padrão `pt-BR`) afeta apenas mensagens de erro/textos. |
| Ações não-CRUD | Sub-recurso verbal em `POST`: `/transactions/{id}/pay`, `/invoices/{id}/payments`, `/debt-plans/simulate`. |
| Atualização | `PUT` para substituição do recurso editável; `PATCH` não é usado no MVP (evita ambiguidade de semântica de merge). |
| Concorrência | Respostas de recurso individual trazem `ETag` (derivado de `xmin`); `PUT`/`DELETE` aceitam `If-Match` → `412 Precondition Failed` se divergente. |

## 2. Versionamento

- Versão no caminho (`/api/v1`), via `Asp.Versioning.Http` (**NEEDS VALIDATION** de compatibilidade com .NET 10 no momento da implementação; alternativa: grupos `MapGroup("/api/v1")` manuais).
- Mudanças compatíveis (novos campos opcionais, novos endpoints) não mudam versão.
- Mudança incompatível → `/api/v2` coexistindo por pelo menos 6 meses; endpoints obsoletos marcados com header `Deprecation` e `Sunset`.
- Um documento OpenAPI por versão: `/openapi/v1.json`.

## 3. Autenticação e autorização

| Fase | Mecanismo |
|---|---|
| MVP (first-party) | Cookie do ASP.NET Core Identity (`HttpOnly`, `Secure`, `SameSite=Lax`) + **antiforgery**: requisições mutáveis exigem header `X-XSRF-TOKEN` validado (`IAntiforgery`). Mesmo domínio da aplicação. CORS desabilitado. |
| V2 (mobile/terceiros) | Tokens de acesso (OAuth 2.0 / OIDC) — biblioteca a decidir em ADR (candidatos: OpenIddict, Identity bearer tokens). Escopos por módulo. |

- Usuário não autenticado → `401`. Sem associação ao workspace → **`404`** (não revela existência do workspace). Associado sem permissão → `403`.
- Autorização por **policy** nomeada (`Workspace.Transactions.Write`, etc.), avaliada pelo `WorkspaceAuthorizationHandler` com o papel do membro (matriz em `06-business-rules.md`).
- Gate de assinatura: escrita em workspace `Suspended`/`Canceled`/`Expired` → `402 Payment Required` com `ProblemDetails` `type=.../subscription-inactive` (BR-SUB-003/004).
- Endpoints de plataforma (`/api/admin/...`) **não** fazem parte do MVP: o painel administrativo usa a Application in-process com policies `Platform.*` e 2FA obrigatório.

## 4. Erros — ProblemDetails (RFC 9457)

Todo erro retorna `application/problem+json`:

```json
{
  "type": "https://docs.financialapp/errors/validation",
  "title": "Dados inválidos",
  "status": 400,
  "detail": "Um ou mais campos são inválidos.",
  "instance": "/api/v1/workspaces/0192.../transactions",
  "code": "transaction.validation",
  "traceId": "00-4bf92f...-01",
  "errors": {
    "amount": ["O valor deve ser maior que zero."]
  }
}
```

| `Error.Type` (Result) | HTTP | `type` |
|---|---|---|
| Validation | 400 | `/errors/validation` |
| Unauthorized | 401 | `/errors/unauthorized` |
| (assinatura inativa) | 402 | `/errors/subscription-inactive` |
| Forbidden | 403 | `/errors/forbidden` |
| NotFound | 404 | `/errors/not-found` |
| Conflict | 409 | `/errors/conflict` (inclui conflito de idempotência) |
| (concorrência) | 412 | `/errors/precondition-failed` |
| (rate limit) | 429 | `/errors/rate-limited` + `Retry-After` |
| Failure | 500 | `/errors/internal` — sem detalhes internos; `traceId` para suporte |

`code` é estável e documentado (`<módulo>.<erro>`), permitindo tratamento no cliente sem depender do texto.

## 5. Paginação, filtros e ordenação

**Decisão: paginação por offset (`page`, `pageSize`) como padrão; cursor apenas em feeds append-only.**

| Critério | Offset | Cursor (keyset) |
|---|---|---|
| Compatível com `SfGrid` (skip/take, total de páginas) | ✓ | ✗ |
| Navegação para página N / total de itens | ✓ | ✗ |
| Desempenho em volumes por workspace (≈ dezenas de milhares de linhas — ver `09 §7`) | Adequado com índices | Melhor, mas desnecessário |
| Estabilidade com inserções concorrentes | Pode duplicar/pular itens | ✓ |

Justificativa: o volume é particionado por workspace e pequeno; usuários navegam por páginas e totais em grades. Cursor é usado em `audit-logs`, `notifications` e futuros feeds de sincronização (`/changes`), onde a estabilidade importa mais que o salto de página.

- Offset: `?page=1&pageSize=50` (padrão 50, máximo 100). Resposta:
  ```json
  { "items": [ ... ], "page": 1, "pageSize": 50, "totalCount": 1234 }
  ```
- Cursor: `?limit=50&cursor=<opaco>` → `{ "items": [...], "nextCursor": "..." }`. Cursor é base64url de `(ordenação, id)`, assinado com Data Protection para não ser forjado.
- Filtros: parâmetros explícitos e tipados por endpoint (sem linguagem de consulta genérica/OData). Ex.: `?from=2026-10-01&to=2026-10-31&accountId=...&categoryId=...&tagId=...&memberId=...&status=pending&type=expense&q=mercado`.
- Ordenação: `?sort=date:desc,amount:asc` restrita a uma lista branca por endpoint. Desempate sempre por `id`.
- Período padrão de listagens de transações: mês corrente.

## 6. Idempotência

- Header `Idempotency-Key` (UUID gerado pelo cliente) **obrigatório** em: criação de transação/transferência/parcelamento, pagamento de fatura, registro de pagamento de dívida, confirmação de importação, início de trial/assinatura, troca de meio de pagamento, solicitação de exportação/exclusão de dados.
- Opcional nos demais `POST`.
- Armazenamento em `infra.idempotency_keys` por (usuário, chave) por 24 h com hash do corpo: mesma chave + mesmo corpo → repete a resposta original; mesma chave + corpo diferente → `409` `code=idempotency.key_reused`.

## 7. Rate limiting

Via `Microsoft.AspNetCore.RateLimiting`, partições por usuário autenticado (ou IP quando anônimo):

| Política | Escopo | Limite inicial |
|---|---|---|
| `auth` | login, registro, reset de senha, 2FA (páginas Identity e endpoints) | 5/min por IP + e-mail; lockout do Identity após 5 falhas |
| `api-default` | demais endpoints autenticados | 300/min por usuário |
| `api-heavy` | simulações, projeções, relatórios, export | 30/min por usuário |
| `import` | upload de arquivos | 10/hora por workspace |
| `privacy-export` | exportação LGPD | 1/dia por usuário |
| `webhooks` | `/api/webhooks/*` | 600/min por provedor (proteção, não limite de negócio) |
| `invitations` | convites | 20/dia por workspace (BR-INV-007) |

Valores são iniciais e ajustáveis por configuração.

## 8. Catálogo de endpoints

Legenda de papel mínimo: **O** Owner · **A** Admin · **M** Member · **V** Viewer · **U** qualquer usuário autenticado · **—** anônimo. `★` = exige `Idempotency-Key`.

### 8.1 Usuário e workspaces

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/api/v1/me` | U | Perfil (nome, e-mail, locale, 2FA ativo). |
| PUT | `/api/v1/me` | U | Atualiza nome/locale. |
| GET | `/api/v1/me/workspaces` | U | Workspaces do usuário com papel e status de assinatura. |
| POST | `/api/v1/workspaces` | U | Cria workspace `{ name, type, timeZoneId }` (BR-WS-004). |
| GET | `/api/v1/workspaces/{wid}` | V | Detalhe do workspace. |
| PUT | `/api/v1/workspaces/{wid}` | A | Nome, fuso, locale. |
| POST | `/api/v1/workspaces/{wid}/convert-to-family` | O | BR-WS-005. |
| DELETE | `/api/v1/workspaces/{wid}` | O | Solicita exclusão (carência 30 dias, reautenticação recente exigida). |
| POST | `/api/v1/workspaces/{wid}/cancel-deletion` | O | Cancela exclusão pendente. |
| GET/PUT | `/api/v1/workspaces/{wid}/onboarding` | A | Respostas do onboarding (passos). |
| POST | `/api/v1/workspaces/{wid}/onboarding/complete` | A | Conclui e gera diagnóstico inicial. |

### 8.2 Membros e convites

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/members` | V | Lista membros. |
| POST | `/workspaces/{wid}/members/dependents` | A | Cria dependente sem login (BR-MEM-003). |
| PUT | `/workspaces/{wid}/members/{mid}/role` | A (O para Admin) | Altera papel (BR-MEM-006). |
| DELETE | `/workspaces/{wid}/members/{mid}` | A (O para Admin) | Remove membro. |
| POST | `/workspaces/{wid}/members/me/leave` | M | Sair do workspace (não-Owner). |
| POST | `/workspaces/{wid}/ownership-transfers` | O | Inicia transferência de propriedade. |
| POST | `/api/v1/ownership-transfers/{id}/accept` | U | Aceite pelo destinatário. |
| GET | `/workspaces/{wid}/invitations` | A | Convites pendentes. |
| POST | `/workspaces/{wid}/invitations` | A | `{ email, role, relationship }`. |
| POST | `/workspaces/{wid}/invitations/{iid}/resend` | A | Novo token (BR-INV-004). |
| DELETE | `/workspaces/{wid}/invitations/{iid}` | A | Revoga. |
| GET | `/api/v1/invitations/{token}` | — | Dados mínimos do convite (nome do workspace, papel) — não revela e-mail completo. |
| POST | `/api/v1/invitations/{token}/accept` | U | BR-INV-005. |
| POST | `/api/v1/invitations/{token}/decline` | U | — |

(Rotas desta seção em diante omitem o prefixo `/api/v1`.)

### 8.3 Assinatura (detalhes em `13-subscription-billing.md`)

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/subscription` | O | Estado, datas, meio de pagamento mascarado. Membros veem apenas `status` via `/me/workspaces`. |
| POST | `/workspaces/{wid}/subscription/trial` ★ | O | `{ paymentMethodToken, planCode, acceptedTermsVersion }` — token gerado pelo SDK do gateway no navegador. |
| PUT | `/workspaces/{wid}/subscription/payment-method` ★ | O | Troca meio de pagamento (token). |
| POST | `/workspaces/{wid}/subscription/cancel` | O | `{ reason, atPeriodEnd: true }`. |
| POST | `/workspaces/{wid}/subscription/reactivate` ★ | O | Reativação. |
| GET | `/workspaces/{wid}/subscription/payments` | O | Histórico de cobranças. |

### 8.4 Contas

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/accounts` | V | Lista com saldo atual e previsto do mês (`?status=active`). |
| POST | `/workspaces/{wid}/accounts` | A | `{ name, type, institutionId?, initialBalance, initialBalanceDate, includeInTotal, color, icon }`. |
| GET | `/workspaces/{wid}/accounts/{id}` | V | Detalhe + saldo. |
| PUT | `/workspaces/{wid}/accounts/{id}` | A | Edição. |
| POST | `/workspaces/{wid}/accounts/{id}/archive` | A | BR-ACC-009. |
| POST | `/workspaces/{wid}/accounts/{id}/unarchive` | A | — |
| DELETE | `/workspaces/{wid}/accounts/{id}` | A | Só sem transações (BR-ACC-010). |
| POST | `/workspaces/{wid}/accounts/{id}/balance-adjustments` ★ | A | `{ actualBalance, date }` → cria ajuste (BR-ACC-007). |
| GET | `/workspaces/{wid}/accounts/{id}/statement` | V | Extrato com saldo acumulado `?from&to`. |
| GET | `/api/v1/institutions` | U | Catálogo de instituições `?q=`. |

### 8.5 Transações

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/transactions` | V | Lista paginada com filtros (§5). Inclui `isOverdue` derivado. |
| POST | `/workspaces/{wid}/transactions` ★ | M | Receita/despesa/estorno: `{ type, description, amount, date, competenceDate?, status, accountId? \| creditCardId?, categoryId?, splits?, tagIds?, notes?, responsibleMemberId?, installments?: { count, mode: "total"\|"perInstallment", cashPrice? }, recurrence?: { frequency, interval, anchorDay?, endDate?, maxOccurrences? } }`. Com `installments` cria `InstallmentPlan`; com `recurrence` cria `RecurringTransaction`. |
| GET | `/workspaces/{wid}/transactions/{id}` | V | Detalhe (splits, tags, anexos, vínculos). |
| PUT | `/workspaces/{wid}/transactions/{id}` | M¹ | Edição; para recorrências exige `?scope=this\|thisAndFollowing\|all` (BR-REC-006..008); para parcelas `?scope=this\|remaining`. |
| DELETE | `/workspaces/{wid}/transactions/{id}` | M¹ | Soft delete; `?scope=` idem. |
| POST | `/workspaces/{wid}/transactions/{id}/pay` ★ | M¹ | `{ paidDate, amount?, accountId? }` → `Paid`. |
| POST | `/workspaces/{wid}/transactions/{id}/unpay` | M¹ | Volta a `Pending`. |
| POST | `/workspaces/{wid}/transactions/{id}/cancel` | M¹ | `Canceled`. |
| PUT | `/workspaces/{wid}/transactions/{id}/splits` | M¹ | Define/remove split (BR-TXN-011). |
| POST | `/workspaces/{wid}/transactions/{id}/attachments` | M¹ | `multipart/form-data` (BR-TXN-013). |
| GET | `/workspaces/{wid}/transactions/{id}/attachments` | V | Lista os anexos e se quem chama pode alterá-los. |
| GET | `/workspaces/{wid}/attachments/{aid}` | V | Download pelo próprio endpoint autorizado, sempre como `attachment` (ADR-017). |
| DELETE | `/workspaces/{wid}/attachments/{aid}` | M¹ | — |
| POST | `/workspaces/{wid}/transfers` ★ | M | `{ fromAccountId, toAccountId, amount, date, status, description? }` → duas pernas (BR-TXN-009). |
| PUT/DELETE | `/workspaces/{wid}/transfers/{transferGroupId}` | M¹ | Altera/exclui as duas pernas. |
| POST | `/workspaces/{wid}/transactions/bulk` | M | Ações em lote `{ ids[], action: "categorize"\|"tag"\|"pay"\|"delete", ... }` (máx. 200). |

¹ Member apenas sobre transações que criou ou das quais é responsável (BR-MEM-008).

### 8.6 Categorias e tags

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/categories` | V | Árvore `?kind=expense&includeArchived=false`. |
| POST | `/workspaces/{wid}/categories` | A | `{ name, kind, parentId?, expenseClass?, icon, color }`. |
| PUT | `/workspaces/{wid}/categories/{id}` | A | — |
| POST | `/workspaces/{wid}/categories/{id}/archive` | A | — |
| POST | `/workspaces/{wid}/categories/{id}/merge` | A | `{ targetCategoryId }` (BR-CAT-006). |
| GET/POST | `/workspaces/{wid}/tags` | V / M | — |
| PUT/DELETE | `/workspaces/{wid}/tags/{id}` | M | — |

### 8.7 Cartões e faturas

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/credit-cards` | V | Lista com limite total, utilizado, disponível e fatura atual. |
| POST | `/workspaces/{wid}/credit-cards` | A | `{ name, brand, creditLimit, closingDay, dueDay, closingDayGoesToNext?, paymentAccountId?, last4? }`. |
| GET/PUT | `/workspaces/{wid}/credit-cards/{id}` | V / A | Alteração de ciclo retorna prévia de realocação com `?preview=true` (BR-CARD-005). |
| POST | `/workspaces/{wid}/credit-cards/{id}/archive` | A | — |
| GET | `/workspaces/{wid}/credit-cards/{id}/invoices` | V | Faturas `?from=2026-01&to=2027-06` (passadas e futuras projetadas). |
| GET | `/workspaces/{wid}/credit-cards/{id}/invoices/{referenceMonth}` | V | Detalhe da fatura (`2026-11`) com lançamentos. |
| POST | `/workspaces/{wid}/invoices/{invoiceId}/payments` ★ | M | `{ accountId, amount, date }` → `CardPayment` (BR-BILL-009..011). |
| GET | `/workspaces/{wid}/installment-plans` | V | Parcelamentos ativos com parcelas restantes. |
| GET/PUT/DELETE | `/workspaces/{wid}/installment-plans/{id}` | V / M¹ | BR-INST-008/009. |

### 8.8 Orçamento e recorrências

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/budgets/{month}` | V | `2026-10`: itens com planejado, realizado, restante, percentual. |
| PUT | `/workspaces/{wid}/budgets/{month}` | A | Substitui itens `{ items: [{ categoryId, plannedAmount }] }`. |
| POST | `/workspaces/{wid}/budgets/{month}/copy-from/{sourceMonth}` | A | BR-BUD-007. |
| GET | `/workspaces/{wid}/budgets/{month}/suggestion` | A | Sugestão pela média de 3 meses. |
| GET | `/workspaces/{wid}/recurring-transactions` | V | — |
| POST | `/workspaces/{wid}/recurring-transactions` | M | — |
| GET/PUT/DELETE | `/workspaces/{wid}/recurring-transactions/{id}` | V / M¹ | PUT aplica BR-REC-008 ("todas"). |
| POST | `/workspaces/{wid}/recurring-transactions/{id}/pause` · `/resume` | M¹ | BR-REC-009. |
| POST | `/workspaces/{wid}/recurring-transactions/{id}/skip` | M¹ | `{ occurrenceDate }`. |

### 8.9 Dívidas e planos de quitação

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/debts` | V | Lista com saldo, taxa mensal equivalente, atraso derivado, totais. |
| POST | `/workspaces/{wid}/debts` | A | Campos de BR-DEBT-002. |
| GET/PUT/DELETE | `/workspaces/{wid}/debts/{id}` | V / A | — |
| POST | `/workspaces/{wid}/debts/{id}/payments` ★ | A | `{ date, amount, principal?, interest?, fees?, kind, createTransaction: { accountId, categoryId }? }`. |
| POST | `/workspaces/{wid}/debts/{id}/balance-updates` | A | `{ balance, referenceDate }` (BR-DEBT-007). |
| GET | `/workspaces/{wid}/debts/{id}/balance-history` | V | — |
| POST | `/workspaces/{wid}/debt-plans/simulate` | V | **Sem persistência**. `{ strategies: ["avalanche","snowball",...], monthlyBudget, extraMonthly?, lumpSums?: [{date, amount}], customPriority?: [debtId], debtIds? }` → por estratégia: meses, data estimada sem dívidas, total pago, juros, economia, cronograma mensal resumido, premissas, `engineVersion`. Rate limit `api-heavy`. |
| GET | `/workspaces/{wid}/debt-plans` | V | Planos salvos. |
| POST | `/workspaces/{wid}/debt-plans` | A | Salva cenário; `{ ..., activate: bool }`. |
| GET/PUT/DELETE | `/workspaces/{wid}/debt-plans/{id}` | V / A | GET recalcula com dados atuais e informa desvio vs. resumo salvo. |
| POST | `/workspaces/{wid}/debt-plans/{id}/activate` | A | BR-DEBT-011. |

### 8.10 Fluxo de caixa, simulações e dashboard

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/dashboard` | V | Payload agregado do dashboard (saldo consolidado, receitas/despesas do mês, resultado previsto, próximas contas, faturas, orçamento resumido, diagnóstico, metas, insights). Variante "recuperação" quando aplicável. |
| GET | `/workspaces/{wid}/cash-flow/forecast` | V | `?horizon=30d\|60d\|90d\|6m\|12m&includeGoalContributions=true` → série (dia/mês), `futureCashDeficit`, decomposição e eventos (BR-CF-*). |
| GET | `/workspaces/{wid}/cash-flow` · `/workspaces/{wid}/cash-flow/outlook` | V | **Implementado (2026-10):** `?days=30\|60\|90&explainOn=` (série diária, déficit, explicação) e `/outlook?months=6\|12` (mês a mês com premissa de gastos variáveis). `includeGoalContributions` entra com metas (T-202). |
| GET | `/workspaces/{wid}/financial-health` | V | **Implementado (2026-10, T-201):** 8 indicadores (valor, classificação, explicação, números usados, ações) e `history` dos fechamentos mensais. |
| GET/PUT | `/workspaces/{wid}/emergency-fund` · GET `/net-worth` · POST/PUT/DELETE `/assets`, `/assets/{id}/valuations`, `/liabilities` | V / A | **Implementado (2026-10, T-203):** reserva (DEM, alvo, acumulado, contas de reserva) e patrimônio (composição e evolução). Bens e passivos exigem `AccountsManage`; configurar a reserva, `GoalsManage`. |
| GET/PUT/DELETE | `/workspaces/{wid}/debts/plan/saved` | V / A | **Implementado (2026-10, T-200):** plano de quitação salvo e acompanhamento (planejado × pago, desvio, nova data). `GET /debts/plan` aceita `customOrder` (estratégia personalizada). |
| GET · PUT | `/workspaces/{wid}/recovery-plan` · `/recovery-plan/dashboard` | V / A | **Implementado (2026-10, T-204):** as 7 etapas do plano de recuperação e o histórico mensal; o PUT liga ou desliga o destaque no Início (`SettingsManage`). |
| POST | `/workspaces/{wid}/simulations/purchase` | V | **Implementado (2026-10, T-206):** "Posso comprar?" com os cenários à vista, parcelado no cartão e adiado; nada é gravado (`SimulationsRun`). |
| GET · POST | `/workspaces/{wid}/insights` · `/insights/refresh` · `/insights/{id}/dismiss` | V / M | **Implementado (2026-10, T-207):** insights ativos por prioridade; recalcular e dispensar exigem `TransactionsWrite`. |
| POST | `/workspaces/{wid}/simulations/purchase` | V | "Posso comprar?" `{ description, amount, paymentMode: "cash"\|"installments"\|"card", installments?, creditCardId?, accountId?, date }` → cenários com impacto em orçamento, fluxo, comprometimento de renda, metas e plano de dívidas. Sem persistência. |
| GET | `/workspaces/{wid}/payables` | V | Contas a pagar/receber `?from&to&status` (inclui faturas). |

### 8.11 Metas, reserva e patrimônio

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET/POST | `/workspaces/{wid}/goals` | V / A | Inclui contribuição necessária e previsão (BR-GOAL-003/004). **Implementado (2026-10, T-202):** também `GET/PUT/DELETE /goals/{id}`, `POST /goals/{id}/status` e `POST/DELETE /goals/{id}/contributions` (aportes exigem `GoalsContribute`). |
| GET/PUT/DELETE | `/workspaces/{wid}/goals/{id}` | V / A | — |
| POST | `/workspaces/{wid}/goals/{id}/contributions` ★ | M | `{ amount, kind, date, transactionId? }`. |
| DELETE | `/workspaces/{wid}/goals/{id}/contributions/{cid}` | A | — |
| GET | `/workspaces/{wid}/emergency-fund` | V | DEM, origem do cálculo (histórico/declarado/manual), alvo, acumulado, cobertura. |
| PUT | `/workspaces/{wid}/emergency-fund` | A | `{ targetMonths, manualEssentialMonthly?, reserveAccountIds[] }`. |
| GET/POST | `/workspaces/{wid}/assets` | V / A | — |
| GET/PUT/DELETE | `/workspaces/{wid}/assets/{id}` | V / A | — |
| POST | `/workspaces/{wid}/assets/{id}/valuations` | A | — |
| GET/POST | `/workspaces/{wid}/liabilities` · `/{id}` | V / A | Passivos manuais. |
| GET | `/workspaces/{wid}/net-worth` | V | Atual + composição (BR-NW-*). |
| GET | `/workspaces/{wid}/net-worth/history` | V | Snapshots `?from&to`. |

### 8.12 Inteligência e relatórios

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/financial-health` | V | Indicadores atuais com valor, classificação, explicação, ações e `methodologyVersion`. |
| GET | `/workspaces/{wid}/financial-health/history` | V | `?indicator=&from&to`. |
| GET | `/workspaces/{wid}/diagnosis` | V | Diagnóstico mais recente + etapa do plano de recuperação. |
| GET | `/workspaces/{wid}/recovery-plan` | V | Etapas, objetivos, ações, progresso, premissas (V1). |
| GET | `/workspaces/{wid}/insights` | V | `?status=new`. |
| POST | `/workspaces/{wid}/insights/{id}/dismiss` · `/acted-on` | V | Feedback do usuário. |
| GET | `/workspaces/{wid}/reports/{report}` | V | **Implementado (2026-10, T-208):** `income-vs-expense, expenses-by-category, monthly-flow, spending-trend, budget, debts, net-worth, goals` com `from, to, accountId, categoryId, memberId, tagId` (competência; `basis=cash`, `cards` e `financial-health`/`cash-flow-forecast` ainda não). Planejado: `report ∈ income-vs-expense, expenses-by-category, monthly-flow, spending-trend, net-worth, debts, cards, budget, goals, financial-health, cash-flow-forecast`; filtros comuns `from, to, accountId, categoryId, memberId, tagId, basis=competence\|cash`. |
| GET | `/workspaces/{wid}/reports/{report}/export` | V | **Implementado (2026-10, T-304, FIN-078):** `format=csv\|xlsx\|pdf` e os mesmos filtros do relatório. Sempre como arquivo (`Content-Disposition: attachment`); cada exportação é auditada (`reports.exported`). CSV para o Excel em português (`;`, vírgula decimal, UTF-8 com BOM, proteção contra fórmulas); XLSX e PDF gerados sem biblioteca externa. |
| GET / POST / DELETE | `/workspaces/{wid}/deletion` | O | **Implementado (2026-10-05):** situação, pedido (`{ password, confirmationName }` → `202` com a data do expurgo) e cancelamento da exclusão do espaço (BR-WS-009). |
| GET | `/workspaces/{wid}/family?month=` | V | **Implementado (2026-10, T-303):** visão por membro no mês, saldo do rateio e acertos sugeridos (BR-FAM). Exige espaço familiar com a flag `FamilySharing`. |
| PUT | `/workspaces/{wid}/transactions/{id}/shares` | M¹ | `[{ memberId, amount }]`; lista vazia desfaz (BR-FAM-002). |
| POST / DELETE | `/workspaces/{wid}/family/settlements[/{id}]` | M² | Registra ou exclui acerto entre membros (BR-FAM-005). |
| POST | `/workspaces/{wid}/exports` ★ | A | Planejado, ainda não necessário: `{ report, format, filters }` → job assíncrono com `GET /exports/{id}`. Os relatórios atuais (até 24 meses) são pequenos e saem na hora por `reports/{report}/export`. |

### 8.13 Importação e categorização

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| POST | `/workspaces/{wid}/imports` | M | `multipart` `{ file, accountId? \| creditCardId? }` → lote `uploaded` + prévia. |
| GET | `/workspaces/{wid}/imports/{id}` | M | Status, mapeamento detectado, contagens. |
| PUT | `/workspaces/{wid}/imports/{id}/mapping` | M | `{ columns: { date, description, amount, type? }, dateFormat, decimalSeparator, signConvention }`. |
| GET | `/workspaces/{wid}/imports/{id}/rows` | M | Linhas paginadas com sugestão, duplicidade e problemas. |
| PUT | `/workspaces/{wid}/imports/{id}/rows` | M | Decisões em lote `[{ rowId, decision, categoryId? }]`. |
| POST | `/workspaces/{wid}/imports/{id}/confirm` ★ | M | Executa importação (BR-IMP-003). |
| POST | `/workspaces/{wid}/imports/{id}/undo` | M | BR-IMP-006. |
| DELETE | `/workspaces/{wid}/imports/{id}` | M | Cancela lote não confirmado. |
| GET/POST | `/workspaces/{wid}/categorization-rules` | V / A | — |
| PUT/DELETE | `/workspaces/{wid}/categorization-rules/{id}` | A | — |
| POST | `/workspaces/{wid}/categorization-rules/test` | A | `{ description }` → categoria sugerida e origem. |

### 8.14 Open Finance (V2 — contrato provisório, ver `19-open-finance.md`)

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/workspaces/{wid}/bank-connections` | A | — |
| POST | `/workspaces/{wid}/bank-connections` | A | Inicia fluxo de consentimento no provedor → `{ redirectUrl }`. |
| POST | `/workspaces/{wid}/bank-connections/{id}/refresh-consent` | A | — |
| DELETE | `/workspaces/{wid}/bank-connections/{id}` | A | Revoga consentimento. |
| POST | `/workspaces/{wid}/bank-connections/{id}/sync` | A | Enfileira sincronização. |
| PUT | `/workspaces/{wid}/bank-connections/{id}/accounts/{bankAccountId}/mapping` | A | Mapeia conta externa → conta/cartão local. |

### 8.15 Notificações

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/me/notifications` | U | Cursor; `?unreadOnly=true`. |
| POST | `/me/notifications/{id}/read` · `/me/notifications/read-all` | U | — |
| GET/PUT | `/me/notification-preferences` | U | Por workspace × tipo × canal (BR-NOTIF-001/003). |

### 8.16 Privacidade (LGPD)

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| GET | `/me/privacy/consents` | U | Consentimentos vigentes e histórico. |
| POST | `/me/privacy/consents/{type}/revoke` | U | `RevokeConsent` (quando a base legal for consentimento). |
| POST | `/me/privacy/exports` ★ | U | `ExportMyData` → job; rate limit 1/dia (BR-LGPD-002). |
| GET | `/me/privacy/exports/{id}` | U | Status + link temporário (7 dias). |
| POST | `/me/privacy/account-deletion` ★ | U | `DeleteMyAccount`: reautenticação recente; bloqueado se for Owner de workspace Family com outros membros sem transferir propriedade; carência de 30 dias. |
| DELETE | `/me/privacy/account-deletion` | U | Cancela durante a carência. |
| GET | `/workspaces/{wid}/audit-logs` | A | Cursor; ações do workspace (sem dados de outros workspaces). |

### 8.17 Webhooks

| Método | Rota | Papel | Descrição |
|---|---|---|---|
| POST | `/api/webhooks/{provider}` | — (assinatura do provedor) | `provider ∈ mercado-pago, stripe, fake (somente Development)`. Fora do versionamento `/v1` (contrato definido pelo provedor). |

Processamento:
1. Validar assinatura/autenticidade conforme documentação oficial do provedor (Mercado Pago: header de assinatura com segredo do webhook; Stripe: header `Stripe-Signature`) — detalhes exatos **NEEDS VALIDATION** na documentação oficial no momento da implementação e registrados em `13-subscription-billing.md`.
2. Inserir em `infra.inbox_webhook_events` com `UNIQUE (provider, event_id)`; duplicado → responder `200` sem reprocessar.
3. Responder `200`/`2xx` rapidamente (sem processamento síncrono pesado).
4. Job processa o evento: **consulta o recurso na API do provedor** (não confia apenas no payload), aplica transição na `Subscription`, grava `PaymentEvent`, publica eventos de domínio.
5. Assinatura inválida → `401`, registrado em log de segurança (sem payload completo).
6. Endpoint isento de antiforgery e de autenticação por cookie; protegido por rate limit e, quando o provedor publicar faixas de IP, por allowlist opcional.

### 8.18 Operacionais (não versionados)

| Rota | Descrição |
|---|---|
| `GET /health/live` | Liveness (processo). Anônimo. |
| `GET /health/ready` | Readiness (PostgreSQL, storage de jobs). Restrito à rede interna. |
| `GET /openapi/v1.json` | Documento OpenAPI (habilitado em Development/Staging; em Production apenas autenticado ou desabilitado). |

## 9. OpenAPI

- Geração com `Microsoft.AspNetCore.OpenApi` (`AddOpenApi()` / `MapOpenApi()`), um documento por versão.
- Cada endpoint declara `WithName`, `WithSummary`, `WithTags(<módulo>)`, `Produces<T>`, `ProducesProblem(...)` e a policy exigida (extensão `x-required-role`).
- Transformers: esquema `Money` como string decimal; headers `Idempotency-Key` e `X-XSRF-TOKEN` documentados; `ProblemDetails` comum.
- UI interativa de documentação (ex.: Scalar) apenas fora de Production — pacote a decidir (**NEEDS VALIDATION**).
- Testes de contrato: snapshot do documento OpenAPI versionado em `tests/` para detectar mudanças incompatíveis no CI.

## 10. Implementação (padrão por endpoint)

```csharp
group.MapPost("/", async (
        Guid workspaceId,
        CreateTransactionRequest request,
        ICommandHandler<CreateTransactionCommand, TransactionDto> handler,
        CancellationToken ct) =>
    {
        var result = await handler.Handle(request.ToCommand(workspaceId), ct);
        return result.ToHttpResult(dto => TypedResults.Created($"{dto.Id}", dto));
    })
    .RequireAuthorization(Policies.TransactionsWrite)
    .RequireIdempotencyKey()
    .WithName("CreateTransaction")
    .WithTags("Transactions");
```

- Endpoints são finos: mapeiam request → command, chamam o handler, mapeiam `Result` → HTTP. Nenhuma regra de negócio na camada Web.
- `ITenantContext` é preenchido a partir de `{workspaceId}` por um endpoint filter que valida a associação **antes** do handler.
- Testes de integração por endpoint: sucesso, validação, 401, 403 por papel, **404 cross-tenant** (workspace de outro usuário), idempotência quando aplicável.

# 23 — Estratégia de Testes

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: CLAUDE.md §10–11, [14-financial-engine](14-financial-engine.md), [15](15-debt-engine.md), [16](16-cashflow-engine.md), [17](17-budget-engine.md), [18](18-financial-health.md).

## 1. Objetivos

1. **Exatidão financeira**: engines reproduzem os valores documentados, ao centavo.
2. **Isolamento entre tenants**: nenhuma consulta ou comando atravessa `WorkspaceId`.
3. **Autorização**: cada papel faz exatamente o que deve.
4. **Assinatura confiável**: máquina de estados correta e webhooks idempotentes.
5. **Arquitetura protegida**: regras de dependência e proibições verificadas automaticamente.

## 2. Pirâmide e ferramentas

| Camada | Projeto | Ferramentas | Escopo | Executa em |
|---|---|---|---|---|
| Unitários | `FinancialApp.UnitTests` | xUnit v3, Shouldly, NSubstitute, (FsCheck opcional) | Domain (entidades, VOs, engines), validadores, handlers com portas substituídas | Todo PR, < 1 min |
| Componentes UI | `FinancialApp.UnitTests` (pasta `Web/`) | bUnit | Componentes do Design System e telas críticas (formulários, empty states) | Todo PR |
| Integração | `FinancialApp.IntegrationTests` | xUnit v3, Testcontainers (PostgreSQL 17), `WebApplicationFactory` | EF Core/migrations, query filters, interceptors, endpoints `/api/v1`, webhooks, jobs | Todo PR (Docker no CI) |
| Arquitetura | `FinancialApp.ArchitectureTests` | NetArchTest | Dependências entre camadas, convenções, proibições | Todo PR |
| E2E | `tests/FinancialApp.E2E` (Fase posterior) | Playwright for .NET | Jornadas críticas no navegador | Nightly + antes de release |
| Segurança | pipeline | OWASP ZAP baseline, `dotnet list package --vulnerable`, secret scanning | Headers, cookies, CSRF, dependências | Nightly + release |
| IA (V2) | `tests/FinancialApp.AiEvals` | eval set próprio | ver 20-ai-architecture §7 | Sob demanda / release |

Licenças: **não** usar FluentAssertions v8+ (CLAUDE.md §2).

## 3. Convenções

- Nome: `Metodo_Cenario_ResultadoEsperado` ou classes por cenário (`Scenario_8000_5000_15000`).
- Datas sempre fixas nos testes (`AsOf` explícito; `FakeTimeProvider` de `Microsoft.Extensions.TimeProvider.Testing`). Proibido `DateTime.Now`/`Today`.
- Valores esperados escritos como literais `decimal` (`19765.76m`), **nunca** recalculados pela mesma fórmula do código sob teste.
- Fixtures compartilhadas em `tests/FinancialApp.TestFixtures/` (builders: `WorkspaceBuilder`, `DebtBuilder`, `TransactionBuilder`).
- Integração: um container PostgreSQL por coleção de testes; banco limpo por teste via transação revertida ou Respawn (**NEEDS VALIDATION** de compatibilidade com .NET 10).

## 4. Cobertura mínima

| Área | Meta |
|---|---|
| `FinancialApp.Domain` (inclui engines) | ≥ 90% de linhas e ≥ 85% de branches |
| `FinancialApp.Application` | ≥ 80% |
| Infrastructure/Web | sem meta numérica; cobertos por integração e E2E dos fluxos críticos |

Cobertura é piso, não objetivo; todo bug financeiro corrigido ganha teste de regressão.

## 5. O que testar por engine

| Engine | Casos obrigatórios |
|---|---|
| InstallmentEngine | soma das parcelas = total; centavos na 1ª parcela; fatura de compras no dia do fechamento e após; fechamento 31 em fevereiro (ano comum e bissexto); vencimento no mês seguinte quando `DueDay ≤ ClosingDay` |
| RecurrenceEngine | dia 31 sem deriva; trimestral/anual com 29/02; `EndDate` e `MaxOccurrences`; janela parcial; semanal com `Interval = 2` |
| BudgetEngine | hierarquia mãe/filhas; pagamento de fatura ignorado; parcelas por mês de fatura; salto de limiar; deduplicação; `Planned = 0` |
| CashFlowEngine | exemplo de 16 §4 (−400,00 em 18/12); ordem no mesmo dia; sem duplicar recorrência materializada; cartão só via fatura; overdue em `AsOf`; teto de 400 dias |
| DebtEngine | exemplo de 15 §5 completo; `DEBT_NEVER_PAID_OFF`; `BUDGET_BELOW_MINIMUMS`; teto de 600 meses; empates determinísticos; aporte pontual; excedente não alocado |
| FinancialHealthEngine | fórmulas; faixas nos limites exatos; renda zero; interpolação do score; dados insuficientes |
| FinancialStageClassifier / RecoveryPlanEngine | primeira condição não atendida; etapas já concluídas no diagnóstico |
| InsightEngine | disparo apenas com dados mínimos; cooldown; textos sem placeholders vazios |
| CategorizationEngine | tabela de normalização; precedência regra > histórico > dicionário; limiar de 0,90 |

### Property-based (FsCheck, opcional mas recomendado)

- Para qualquer `total > 0` e `1 ≤ n ≤ 72`: soma das parcelas = total; todas as parcelas > 0; diferença entre parcelas ≤ `0,01 × n`.
- DebtEngine: saldos nunca negativos; `TotalPaid = principal + TotalInterest` (com tolerância zero, pois tudo é arredondado a centavos na mesma regra); com orçamento ≥ orçamento' , meses até quitar não aumenta.
- CashFlowEngine: saldo final = saldo inicial + Σ entradas − Σ saídas.
- Recorrência mensal: nenhuma ocorrência fora da janela; ocorrências estritamente crescentes.

## 6. Tenant isolation e autorização

- Teste de integração **por handler/endpoint** com dois workspaces (A e B): usuário de A tentando ler, listar, atualizar e excluir recurso de B → `NotFound` (não `Forbidden`, para não revelar existência); listagens nunca contêm itens de B.
- Teste de banco: inserir via `DbContext` com `WorkspaceId` divergente do tenant atual → interceptor rejeita; FK composta impede referenciar categoria de outro workspace.
- Teste de arquitetura: todo tipo que implementa `IWorkspaceOwned` tem query filter registrado (verificação via modelo do EF em teste de integração); `IgnoreQueryFilters` só nos tipos allowlisted.
- Matriz de autorização (`Owner/Admin/Member/Viewer` × operação) gerada como teste parametrizado (`[Theory]`) a partir da tabela de permissões oficial (11-security).
- `PlatformAdmin` sem acesso a dados financeiros: endpoints `/admin` não retornam transações/saldos.

## 7. Assinatura e webhooks

- Máquina de estados: todas as transições válidas (`Trialing → Active`, `Active → PastDue`, `PastDue → Active`, `PastDue → Suspended`, `* → Canceled`, `Canceled → Expired`...) e rejeição das inválidas — conforme 13-subscription-billing.
- Idempotência: mesmo evento entregue 2× (e 2× em paralelo) → um único efeito; chave única do inbox.
- Ordem trocada: `payment.approved` chegando antes de `subscription.created` → reconciliação consulta o gateway (`FakePaymentGateway` no teste).
- Assinatura de webhook inválida → 401/400 sem efeito.
- Gate de acesso: workspace `Suspended` não grava dados financeiros (somente leitura/exportação).

## 8. Segurança

OWASP ZAP baseline contra ambiente de staging; testes automatizados de headers (CSP, HSTS, X-Content-Type-Options), cookies (`Secure`, `HttpOnly`, `SameSite`), antiforgery em formulários e na API com cookie, rate limiting em login/registro/esqueci a senha, lockout após tentativas, e verificação de que logs não contêm padrões de PAN/CVV/senha (teste com logger em memória).

## 9. E2E críticos (Playwright)

1. Cadastro → escolha Individual → onboarding → cartão de teste no gateway sandbox (Fake em CI) → trial ativo → diagnóstico exibido.
2. Criar conta, categoria, despesa, receita e transferência → Dashboard reflete saldos.
3. Compra parcelada no cartão → parcelas nas faturas corretas → projeção de fluxo mostra as faturas.
4. Cadastrar dívidas → comparar Avalanche × Snowball → salvar plano.
5. Convite familiar → aceite por outro usuário → Viewer não consegue editar.
6. Pagamento recusado (simulado) → aviso → `PastDue` → regularização.

## 10. Fixtures financeiras (valores esperados)

### F1 — Fluxo comprometido
Renda 5.000,00; essenciais 3.000,00; fatura do cartão 1.200,00; parcela de empréstimo 700,00.
- Margem livre = 5.000 − 3.000 − 1.200 − 700 = **100,00** (2,0%). *Observação: não há déficit; o fluxo é positivo, porém comprometido.*
- Comprometimento = 4.900 / 5.000 = **98%** → sinal `FLOW_COMMITTED`.
- `CashFlowMargin` = 2% → **Atenção**; `EssentialExpenseRatio` = 60% → **Atenção**; `DebtServiceRatio` = 700 / 5.000 = 14% → **Bom**.
- Nota de score do `CashFlowMargin` = **47**.

### F2 — Estratégias de dívidas (`Scenario_8000_5000_15000`)
Dados e resultados em [15-debt-engine §5](15-debt-engine.md). Resumo esperado com orçamento 1.500,00/mês, início out/2026:

| Estratégia | Meses | Juros | Total pago |
|---|---|---|---|
| MinimumOnly | 26 | 7.677,26 | 22.677,26 |
| Avalanche | 14 | 4.765,76 | 19.765,76 |
| CashFlowRelease | 14 | 4.836,46 | 19.836,46 |
| Snowball | 14 | 4.956,43 | 19.956,43 |

Variações: orçamento 2.000,00 → Avalanche 10 meses / 3.005,58; bônus de 5.000,00 em dez/2026 → Avalanche 9 meses / 2.502,48; orçamento 3.000,00 → Avalanche 6 meses / 1.891,70. Saldo da D1 no mês 1 (Avalanche) = 2.690,00.

### F3 — Parcelamentos
| Total | n | Parcelas esperadas |
|---|---|---|
| 6.000,00 | 10 | 10 × 600,00 (ex.: notebook; competências nov, dez, jan... conforme faturas) |
| 1.000,00 | 3 | 333,34 + 2 × 333,33 |
| 100,00 | 7 | 14,26 + 6 × 14,29 (a diferença negativa também vai para a 1ª) |
| 1.999,99 | 12 | 166,62 + 11 × 166,67 |

### F4 — Fatura com fechamento no dia 31 (vencimento dia 10)
| Compra | Fechamento da fatura | Vencimento |
|---|---|---|
| 27/02/2027 | 28/02/2027 | 10/03/2027 |
| 28/02/2027 (dia do fechamento) | 31/03/2027 | 10/04/2027 |
| 28/02/2028 (bissexto) | 29/02/2028 | 10/03/2028 |
| 15/04/2027 | 30/04/2027 | 10/05/2027 |

### F5 — Recorrências
| Regra | Ocorrências esperadas |
|---|---|
| Mensal, dia 31, início 31/01/2027 | 31/01, 28/02, 31/03, 30/04, 31/05/2027 |
| Trimestral, início 30/11/2026 | 30/11/2026, 28/02/2027, 30/05/2027, 30/08/2027 |
| Anual, início 29/02/2028 | 29/02/2028, 28/02/2029, 28/02/2030, 28/02/2031, 29/02/2032 |
| Semanal, `Interval = 2`, início qua 07/10/2026 | 07/10, 21/10, 04/11, 18/11/2026 |

### F6 — Fluxo de caixa com déficit
Dados de [16-cashflow-engine §4](16-cashflow-engine.md): `AsOf` 20/11/2026, saldo 2.150,00 → primeiro déficit em **18/12/2026**, saldo **−400,00**, evento causador "Seguro do carro" (1.250,00). Com o notebook 10 × 500,00: saldo em 18/12 = **−900,00**; comprometimento de renda 22% → 32%.

### F7 — Orçamento
Dados de [17-budget-engine §7](17-budget-engine.md): total 2.400,00 planejado, 2.005,00 realizado, 83,5%; Lazer 106% (`Exceeded`). Sugestão por mediana: (1.180; 1.320; 1.050) → 1.180,00; (0; 210; 340) → 210,00.

### F8 — Taxas e amortização
1,8% a.m. → 23,87% a.a.; 12% a.a. → 0,9489% a.m. (8 casas: 0,00948879); Price 4.000,00 / 4,5% / 12 → PMT 438,66, juros do 1º mês 180,00, saldo após o 1º mês 3.741,34; SAC → 513,33 e 498,33.

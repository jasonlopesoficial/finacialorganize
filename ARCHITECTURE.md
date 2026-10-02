# Arquitetura — Resumo

> Visão executiva. Detalhes em [`docs/07-architecture.md`](docs/07-architecture.md); decisões em [`docs/adr/`](docs/adr/) ([índice](docs/28-adr-index.md)); regras vigentes em [`CLAUDE.md`](CLAUDE.md).

## Em uma frase
**Monólito modular em .NET 10**, com Clean Architecture pragmática, Blazor Web App em modo Interactive Server com Syncfusion, PostgreSQL como única fonte de dados, engines de cálculo financeiro puros e determinísticos, e multitenancy lógica por Workspace.

## Visão de alto nível

```mermaid
flowchart LR
    user["Usuário"] -- "HTTPS" --> web
    subgraph host["FinancialApp.Web (um processo)"]
        web["Blazor Interactive Server<br/>+ /admin"]
        api["API REST /api/v1"]
        jobs["Hangfire (jobs)"]
    end
    web --> appl["Application<br/>(handlers, validação, portas)"]
    api --> appl
    jobs --> appl
    appl --> dom["Domain<br/>(agregados + engines)"]
    infra["Infrastructure<br/>(EF Core, gateways, e-mail, outbox)"] -. "implementa portas" .-> appl
    infra --> db[("PostgreSQL")]
    infra <--> pay["Gateway de pagamento"]
    infra --> mail["E-mail"]
```

## Camadas

| Projeto | Responsabilidade | Depende de |
|---|---|---|
| `FinancialApp.Domain` | Agregados, Value Objects (`Money`, `Rate`), eventos de domínio, **engines** de cálculo | nada |
| `FinancialApp.Application` | Casos de uso por feature (commands/queries/handlers/validators), `Result`, portas | Domain (+ abstrações) |
| `FinancialApp.Infrastructure` | EF Core/PostgreSQL, Identity, interceptors (tenant, auditoria, soft delete, outbox), gateways, Hangfire | Application, Domain |
| `FinancialApp.Web` | Blazor (cliente e admin), Minimal API, webhooks, autorização, composition root | todos |

## Decisões-chave

| Tema | Decisão | ADR |
|---|---|---|
| Plataforma | .NET 10 LTS, C# 14 | [001](docs/adr/ADR-001-dotnet.md) |
| Banco | PostgreSQL 17, `numeric(19,4)` para dinheiro | [002](docs/adr/ADR-002-postgresql.md) |
| UI | Blazor Interactive Server; Identity em Static SSR | [003](docs/adr/ADR-003-blazor.md) |
| Componentes | Syncfusion + Design System próprio (licença pendente) | [004](docs/adr/ADR-004-syncfusion.md) |
| Estrutura | Clean Architecture pragmática, vertical slices | [005](docs/adr/ADR-005-clean-architecture.md) |
| Tenancy | Workspace; query filter + interceptor + FKs compostas | [006](docs/adr/ADR-006-workspace-multitenancy.md) |
| Pagamentos | `IPaymentGateway`, tokenização no cliente, webhooks idempotentes | [007](docs/adr/ADR-007-payment-abstraction.md) |
| Cálculos | Engines puros, versionados, com trilha de explicação | [008](docs/adr/ADR-008-financial-calculation-engine.md) |
| Jobs | Hangfire + PostgreSQL, Outbox/Inbox | [009](docs/adr/ADR-009-background-jobs.md) |
| Open Finance | `IBankConnectionProvider` via agregador autorizado (V2) | [010](docs/adr/ADR-010-open-finance-abstraction.md) |
| API | `/api/v1/workspaces/{id}/…`, OpenAPI nativo | [011](docs/adr/ADR-011-api-versioning-and-auth.md) |
| Erros | `Result<T>`, handlers próprios, sem MediatR | [012](docs/adr/ADR-012-result-pattern-and-no-mediator.md) |
| Observabilidade | OpenTelemetry, health checks, redação | [013](docs/adr/ADR-013-observability-opentelemetry.md) |
| Tipos | Guid v7, `Money`, `Rate`, `DateOnly` | [014](docs/adr/ADR-014-ids-guid-v7-and-money-types.md) |

## Invariantes arquiteturais
1. Nenhuma consulta retorna dados de outro Workspace (testes de isolamento obrigatórios).
2. UI e API chamam handlers; nunca o `DbContext` diretamente.
3. Cálculo financeiro só nos engines; LLM apenas explica.
4. Estado da assinatura decidido pelo backend a partir de webhooks.
5. Nenhum PAN/CVV, senha, token ou segredo em banco, logs ou repositório.
6. Sem Redis, mensageria externa ou microserviços sem ADR justificando.

## Mais detalhes
- Segurança: [`docs/11-security.md`](docs/11-security.md) · [`SECURITY.md`](SECURITY.md)
- Banco: [`docs/09-database-design.md`](docs/09-database-design.md)
- Observabilidade: [`docs/22-observability.md`](docs/22-observability.md)
- Deploy e CI/CD: [`docs/24-deployment.md`](docs/24-deployment.md)

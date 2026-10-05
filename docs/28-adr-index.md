# 28 — Índice de ADRs

> Architecture Decision Records ficam em [`docs/adr/`](adr/). Formato: Status, Data, Context, Decision, Alternatives, Consequences.
> Status possíveis: **Proposto**, **Aceito**, **Aceito com risco**, **Substituído por ADR-###**, **Depreciado**.

| ADR | Título | Status | Data | Decisão em uma linha |
|---|---|---|---|---|
| [ADR-001](adr/ADR-001-dotnet.md) | Plataforma .NET 10 / C# | Aceito | 2026-10-01 | .NET 10 LTS, C# 14, Central Package Management |
| [ADR-002](adr/ADR-002-postgresql.md) | PostgreSQL | Aceito | 2026-10-01 | PostgreSQL 17 + EF Core 10/Npgsql, `numeric(19,4)` |
| [ADR-003](adr/ADR-003-blazor.md) | Blazor Interactive Server | Aceito | 2026-10-01 | Interactive Server; Identity em Static SSR |
| [ADR-004](adr/ADR-004-syncfusion.md) | Syncfusion Blazor | Aceito com risco | 2026-10-01 | Syncfusion + Design System próprio; licença pendente (D3) |
| [ADR-005](adr/ADR-005-clean-architecture.md) | Clean Architecture pragmática | Aceito | 2026-10-01 | 4 projetos, vertical slices, `IAppDbContext` |
| [ADR-006](adr/ADR-006-workspace-multitenancy.md) | Multitenancy por Workspace | Aceito | 2026-10-01 | `workspace_id` + query filter + interceptor + FKs compostas; RLS futuro |
| [ADR-007](adr/ADR-007-payment-abstraction.md) | Abstração de pagamento | Aceito | 2026-10-01 | `IPaymentGateway`, tokenização no cliente, webhooks idempotentes |
| [ADR-008](adr/ADR-008-financial-calculation-engine.md) | Engines determinísticos | Aceito | 2026-10-01 | Funções puras no Domain com trilha de cálculo e versão |
| [ADR-009](adr/ADR-009-background-jobs.md) | Background jobs | Aceito | 2026-10-01 | Hangfire + PostgreSQL, Outbox/Inbox |
| [ADR-010](adr/ADR-010-open-finance-abstraction.md) | Abstração Open Finance | Aceito | 2026-10-01 | `IBankConnectionProvider` via agregador autorizado (V2) |
| [ADR-011](adr/ADR-011-api-versioning-and-auth.md) | API: versionamento e autenticação | Aceito | 2026-10-01 | `/api/v1/workspaces/{id}/…`, cookie no MVP, tokens na V2 |
| [ADR-012](adr/ADR-012-result-pattern-and-no-mediator.md) | Result pattern sem mediator | Aceito | 2026-10-01 | `Result<T>` + handlers próprios + decorators |
| [ADR-013](adr/ADR-013-observability-opentelemetry.md) | Observabilidade | Aceito | 2026-10-01 | OpenTelemetry/OTLP, health checks, redação |
| [ADR-014](adr/ADR-014-ids-guid-v7-and-money-types.md) | IDs e tipos monetários | Aceito | 2026-10-01 | Guid v7; `decimal`/`numeric(19,4)`; `Money`/`Rate` |
| [ADR-015](adr/ADR-015-stripe-gateway.md) | Gateway de pagamento inicial (D1) | Aceito | 2026-10-03 | Stripe (SetupIntent + Billing com teste em dias); Mercado Pago possível depois pela mesma porta |
| [ADR-016](adr/ADR-016-hostinger-vps.md) | Hospedagem (D7) | Aceito | 2026-10-03 | VPS KVM Hostinger em São Paulo, Docker Compose com Caddy, backups e deploy por GitHub Actions |
| [ADR-017](adr/ADR-017-attachment-storage-local-volume.md) | Armazenamento de anexos | Aceito | 2026-10-04 | Volume Docker local fora do webroot, chaves geradas, download por endpoint autorizado, backup cifrado junto do banco |

## ADRs previstos (a redigir quando a decisão for tomada)

| ADR | Tema | Gatilho |
|---|---|---|
| ADR-017 | Provedor de e-mail transacional (D8) | Antes do primeiro e-mail real |
| ADR-018 | Error tracking (D9) | Junto com D7 |
| ADR-019 | Autenticação por token para clientes externos | Início da V2 / PWA |
| ADR-020 | PostgreSQL Row Level Security | Revisão de segurança da V1 |
| ADR-021 | Provedor de Open Finance | Início da V2 |
| ADR-022 | Provedor de LLM e política de dados para IA | Início da V2 |

## Como criar um ADR
1. Copiar a estrutura de um ADR existente, numerar sequencialmente.
2. Status inicial **Proposto**; apresentar opções com vantagens/desvantagens e recomendação.
3. Após aprovação, mudar para **Aceito**, atualizar esta tabela e, se aplicável, o `CLAUDE.md`.
4. ADRs não são editados retroativamente: decisões novas **substituem** as antigas.

# ADR-009 — Background jobs com Hangfire + PostgreSQL e Transactional Outbox

- **Status:** Aceito (validação de compatibilidade pendente)
- **Data:** 2026-10-01

## Context
Há trabalho assíncrono e agendado: recorrências, faturas, snapshots, insights, notificações, e-mails, processamento de webhooks, sincronização bancária, LGPD. Precisamos de retries, agendamento, visibilidade operacional e persistência, sem adicionar infraestrutura (sem Redis/RabbitMQ no MVP).

## Decision
- **Hangfire** com storage **PostgreSQL** (`Hangfire.PostgreSql`, pacote comunitário) no mesmo banco, em schema próprio (`hangfire`).
- Servidor Hangfire no mesmo host no MVP; worker dedicado quando necessário.
- Dashboard do Hangfire protegido por política `PlatformAdmin` (+2FA).
- Efeitos colaterais de domínio via **Transactional Outbox** (`outbox_messages`) e webhooks via **Inbox** (`inbox_messages`), ambos processados por jobs idempotentes.
- Lista de jobs e agendas em `07-architecture.md` §12.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Hangfire + PostgreSQL (escolhida) | Dashboard pronto, retries automáticos, jobs recorrentes (cron), fila persistente, zero infraestrutura extra | Storage PostgreSQL é comunitário; serialização de argumentos exige cuidado; recursos Pro (batches) pagos |
| Quartz.NET | Agendamento poderoso, clustering, store ADO.NET com PostgreSQL | Sem dashboard nativo; retries e fila precisam ser construídos |
| `BackgroundService` + `PeriodicTimer` | Nenhuma dependência | Sem persistência, retry, visibilidade nem coordenação entre instâncias |
| Mensageria (RabbitMQ/Azure Service Bus) | Escala e desacoplamento | Infraestrutura adicional prematura |

## Consequences
- `Hangfire.PostgreSql` mira `netstandard2.0`, portanto é consumível em `net10.0`; ainda assim, **NEEDS VALIDATION**: compatibilidade da versão mais recente do Hangfire Core com ASP.NET Core 10 e do `Hangfire.PostgreSql` com Npgsql 10, via spike na Fase 0.
- Jobs recebem apenas identificadores (nunca dados financeiros) como argumentos, pois argumentos ficam persistidos e visíveis no dashboard.
- Todo job deve ser idempotente e criar escopo de tenant explicitamente.
- Fontes: https://www.hangfire.io/ · https://www.nuget.org/packages/Hangfire.PostgreSql/ · https://www.quartz-scheduler.net/

## Atualização — 2026-10-01 (T-027)
- **Spike concluído:** Hangfire.Core/AspNetCore 1.8.25 + Hangfire.PostgreSql 1.21.1 funcionam em .NET 10 (teste de integração `JobsTests` sobe o servidor no PostgreSQL e registra job recorrente com fuso `America/Sao_Paulo`). D5 resolvida.
- **Outbox fora do Hangfire:** jobs recorrentes do Hangfire têm resolução mínima de 1 minuto, lenta para e-mails transacionais (ex.: recuperação de senha). O outbox roda em `OutboxWorker` (`BackgroundService`, intervalo de 2 s, `SKIP LOCKED`); o Hangfire fica com jobs agendados de negócio (primeiro: `outbox-cleanup`, diário às 03:00).
- **Segurança de dependência:** `Hangfire.Core` traz `Newtonsoft.Json` 11.0.1 (GHSA-5crp-9r3c-p9vr, alta); versão corrigida fixada em `Directory.Packages.props`. A auditoria do NuGet (avisos como erro) bloqueou o build até a correção.

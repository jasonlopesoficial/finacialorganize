# ADR-013 — Observabilidade com OpenTelemetry

- **Status:** Aceito (backend de observabilidade pendente — decisões D7/D9)
- **Data:** 2026-10-01

## Context
Precisamos de logs estruturados, correlação de requisições, métricas técnicas e de negócio, health checks e rastreamento de erros, sem acoplar a aplicação a um fornecedor antes da escolha da cloud. Dados sensíveis jamais podem ser registrados.

## Decision
- `Microsoft.Extensions.Logging` com **logs estruturados** (templates com propriedades nomeadas), exportados via **OpenTelemetry** (logs, traces, métricas) com exportador **OTLP**.
- Instrumentações: ASP.NET Core, HttpClient, EF Core/Npgsql, runtime; `ActivitySource`/`Meter` próprios para engines, jobs e billing.
- `CorrelationId` = `TraceId` do W3C Trace Context, devolvido em header de resposta e incluído em `ProblemDetails`.
- Health checks `/health/live` e `/health/ready` (PostgreSQL, Hangfire, migrations aplicadas).
- Redação obrigatória de dados sensíveis (ver `22-observability.md`).
- Error tracking (Sentry, Application Insights ou Seq) escolhido junto com a cloud.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| OpenTelemetry + OTLP (escolhida) | Padrão aberto, neutro de fornecedor | Configuração inicial maior |
| Serilog + sinks | Ecossistema rico de sinks | Traces/métricas exigem complemento; mais um pacote |
| SDK proprietário (App Insights direto) | Simples na Azure | Lock-in antes da decisão de cloud |

## Consequences
- Em desenvolvimento, painel local via Aspire Dashboard em container ou console exporter (NEEDS VALIDATION da imagem/versão).
- Serilog pode ser adicionado depois como provider, sem alterar chamadas `ILogger`.

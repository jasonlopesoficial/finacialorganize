# 22 — Observabilidade

> Decisão base: [ADR-013](adr/ADR-013-observability-opentelemetry.md). Backend de observabilidade e error tracking dependem das decisões D7 (cloud) e D9 (error tracking) em [`ANALYSIS.md`](ANALYSIS.md).

## 1. Objetivos
- Detectar e diagnosticar falhas antes do cliente (pagamentos, webhooks, jobs, cálculos).
- Correlacionar uma ação do usuário de ponta a ponta (UI → handler → banco → job → e-mail).
- Medir saúde técnica e de negócio **sem** expor dados financeiros ou pessoais.

## 2. Logs estruturados
- `ILogger<T>` com **message templates** e propriedades nomeadas; nunca interpolação de string.
- Preferir `LoggerMessage` source-generated (`[LoggerMessage]`) nos caminhos quentes.
- Exportação por OpenTelemetry (OTLP). Em desenvolvimento: console + Aspire Dashboard local (NEEDS VALIDATION da imagem).
- Escopos de log padrão (adicionados por middleware/decorator): `TraceId`, `SpanId`, `UserId` (GUID, não e-mail), `WorkspaceId`, `Handler`, `JobName`.

| Nível | Uso |
|---|---|
| `Trace`/`Debug` | Somente desenvolvimento; desligado em produção |
| `Information` | Eventos de negócio relevantes (assinatura ativada, importação concluída, job concluído) |
| `Warning` | Situações recuperáveis (webhook duplicado, retry, validação de integração rejeitada) |
| `Error` | Falhas inesperadas que afetam uma operação |
| `Critical` | Indisponibilidade (banco inacessível, falha sistêmica de pagamentos) |

## 3. CorrelationId
- `CorrelationId` = **TraceId W3C** (`traceparent`). Gerado na borda se não vier do cliente.
- Devolvido no header de resposta `X-Correlation-Id` e na propriedade `traceId` de todo `ProblemDetails`.
- Propagado para jobs Hangfire (armazenado nos parâmetros do job como metadado), mensagens de outbox e chamadas HTTP externas.
- Exibido ao usuário em telas de erro ("Código de suporte"), permitindo localizar o incidente sem expor detalhes.

## 4. Traces
Instrumentação automática: ASP.NET Core, HttpClient, EF Core / Npgsql. Instrumentação manual (`ActivitySource("FinancialApp")`):
- execução de handlers (nome do comando, resultado: sucesso/tipo de erro);
- engines (nome, versão, duração, tamanho do input — **nunca valores**);
- jobs (nome, workspaces processados, falhas);
- chamadas ao gateway de pagamento e processamento de webhooks.

Amostragem: 100 por cento em Dev/Staging; em produção, `ParentBased(TraceIdRatioBased)` com taxa inicial de 20 por cento e 100 por cento para erros (NEEDS VALIDATION do suporte do backend escolhido para tail sampling).

## 5. Métricas

### 5.1 Técnicas
| Métrica | Fonte |
|---|---|
| Latência e taxa de erro HTTP por rota | instrumentação ASP.NET Core |
| Circuitos Blazor ativos/desconectados | `Meter` próprio via `CircuitHandler` |
| Duração de queries, pool de conexões | Npgsql |
| Jobs: execuções, falhas, duração, fila | Hangfire + `Meter` próprio |
| Outbox/Inbox: pendentes, idade da mensagem mais antiga, falhas | `Meter` próprio |
| Duração dos engines por tipo | `Meter` próprio |
| GC, threads, memória | runtime |
| Rate limiting: requisições rejeitadas | middleware |

### 5.2 Negócio (agregadas, sem dados pessoais)
`trial_started`, `trial_converted`, `trial_canceled`, `subscription_activated`, `payment_approved`, `payment_failed`, `subscription_suspended`, `onboarding_completed`, `first_account_created`, `first_transaction_created`, `first_budget_created`, `first_debt_plan_created`, `imports_completed`.

Métricas de produto detalhadas (funil, coortes, MRR, churn) vêm do banco/analytics de produto, não de telemetria — ver `01-product-requirements.md`. **Nunca** usar valores monetários de clientes como dimensão de métrica. Dimensões permitidas: plano, tipo de workspace, provedor, resultado.

## 6. Health checks
| Endpoint | Conteúdo | Uso |
|---|---|---|
| `/health/live` | processo responde (sem dependências) | liveness probe |
| `/health/ready` | PostgreSQL acessível, migrations aplicadas, Hangfire storage acessível | readiness probe / balanceador |

- Respostas detalhadas apenas para rede interna ou `PlatformAdmin`; publicamente, somente status.
- Health checks do gateway de pagamento **não** entram no readiness (dependência externa não deve derrubar a aplicação); são monitorados como métrica/alerta.

## 7. Error tracking
- Exceções não tratadas capturadas por middleware global (`IExceptionHandler`) → log `Error` com TraceId → `ProblemDetails` genérico ao cliente.
- Erros de circuito Blazor capturados via `ErrorBoundary` + log.
- Ferramenta (Sentry, Application Insights ou Seq) definida em D9; deve suportar **scrubbing** de dados sensíveis antes do envio.

## 8. Redação — o que NUNCA logar
| Proibido | Observação |
|---|---|
| Senhas, hashes de senha | inclusive em tentativas de login |
| Tokens (cookies, reset de senha, confirmação de e-mail, 2FA, API, OAuth, Open Finance) | |
| Número de cartão (PAN), CVV, data de validade completa junto com outros dados | apenas `brand` + `last4` se indispensável |
| Segredos e connection strings | |
| Payload bruto de webhooks | logar só `provider`, `event_type`, `external_event_id` |
| Descrições, valores e categorias de transações, saldos, dívidas | logar apenas IDs e contagens |
| CPF, telefone, endereço, e-mail completo | usar `UserId`; e-mail mascarado se imprescindível |
| Conteúdo de arquivos importados | apenas nome técnico, tamanho, contagem de linhas |
| Prompts e respostas de IA com dados do cliente | apenas metadados (tokens, latência) |

Mecanismos: `Microsoft.Extensions.Compliance.Redaction` com classificação de dados (`[PersonalData]`, `[FinancialData]`, `[SecretData]`) em DTOs logáveis (NEEDS VALIDATION da API do pacote na versão .NET 10); revisão de código com item específico no checklist; teste automatizado que falha se propriedades classificadas aparecerem em logs capturados.

## 9. Alertas iniciais
| Alerta | Condição | Severidade |
|---|---|---|
| Aplicação indisponível | readiness falhando > 2 min | Crítica |
| Taxa de erro 5xx | > 2 por cento em 5 min | Alta |
| Webhooks de pagamento falhando | qualquer mensagem na inbox com falha após retries | Alta |
| Inbox/outbox atrasada | mensagem pendente mais antiga > 10 min | Alta |
| Falha de job crítico | `SubscriptionLifecycleJob`, `CreditCardInvoiceJob` ou `RecurrenceMaterializationJob` falhou | Alta |
| Pico de pagamentos recusados | > 3x a média de 7 dias | Média |
| Pico de falhas de login / lockouts | > 3x a média | Média (possível ataque) |
| Latência p95 | > 1 s em rotas de leitura por 10 min | Média |
| Certificado TLS | expira em < 14 dias | Média |
| Backup | backup diário ausente | Alta |

## 10. Auditoria × observabilidade
`AuditLog` (persistido no banco, imutável, consultável pelo usuário/admin conforme permissão) **não** é substituído por logs técnicos. Logs técnicos têm retenção curta (proposta: 30 dias); auditoria segue a política de retenção em `12-lgpd.md`.

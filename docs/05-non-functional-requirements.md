# 05 — Requisitos Não Funcionais

> Status: rascunho v0.1 · 2026-10-01. Formato `NFR-###`. Metas são iniciais e revisáveis após medição real em produção.

## 1. Desempenho

| ID | Requisito | Meta |
|---|---|---|
| NFR-001 | Tempo de resposta de handlers de leitura comuns (listas paginadas, dashboard) no servidor | p95 ≤ 300 ms com até 50 mil transações por workspace |
| NFR-002 | Tempo de resposta de comandos (criar/editar transação) | p95 ≤ 250 ms |
| NFR-003 | `CashFlowEngine` 90 dias | ≤ 200 ms para 2 mil eventos projetados |
| NFR-004 | `DebtEngine` comparação de 4 estratégias | ≤ 300 ms para 20 dívidas e horizonte de 360 meses |
| NFR-005 | Primeira renderização útil do dashboard (LCP) em banda larga | ≤ 2,5 s; skeletons em até 300 ms |
| NFR-006 | Listas sempre paginadas e filtradas no servidor | Página padrão 50, máximo 200 |
| NFR-007 | Importação de arquivo | 10 mil linhas processadas em ≤ 60 s, de forma assíncrona |

## 2. Disponibilidade e resiliência

| ID | Requisito | Meta |
|---|---|---|
| NFR-020 | Disponibilidade mensal do app | ≥ 99,5% (MVP), ≥ 99,9% (V2) |
| NFR-021 | RPO (perda máxima de dados) | ≤ 15 min (backup contínuo/PITR do PostgreSQL) |
| NFR-022 | RTO (tempo de recuperação) | ≤ 4 h |
| NFR-023 | Webhooks de pagamento | Nenhum evento perdido: persistidos antes do processamento; retry com backoff; reprocessamento manual |
| NFR-024 | Jobs | Idempotentes, com retry automático e dead-letter visível no admin |
| NFR-025 | Reconexão de circuito Blazor | UI de reconexão amigável; nenhuma perda de dado já confirmado |
| NFR-026 | Restauração de backup testada | Trimestral, documentada |

## 3. Segurança

| ID | Requisito | Meta |
|---|---|---|
| NFR-040 | Conformidade com OWASP ASVS nível 2 (referência) e OWASP Top 10 | Checklist por release |
| NFR-041 | HTTPS obrigatório, HSTS, cookies `Secure`, `HttpOnly`, `SameSite` | 100% |
| NFR-042 | Proteção CSRF (antiforgery) em formulários e API com cookie | 100% |
| NFR-043 | CSP, `X-Content-Type-Options`, `Referrer-Policy`, `frame-ancestors` | Configurados e testados |
| NFR-044 | Rate limiting em login, cadastro, recuperação de senha, convites, webhooks e API | Limites documentados em `11-security.md` |
| NFR-045 | Senhas com hash do ASP.NET Core Identity; política mínima de 10 caracteres + checagem contra senhas vazadas (**NEEDS VALIDATION** do serviço) | — |
| NFR-046 | Nenhum PAN/CVV no servidor, logs ou banco | Verificado por teste e revisão |
| NFR-047 | Secrets fora do repositório; varredura de secrets no CI | 0 secrets versionados |
| NFR-048 | Dependências com vulnerabilidades conhecidas altas/críticas bloqueiam o build | `dotnet list package --vulnerable` no CI |
| NFR-049 | Isolamento entre workspaces | 0 vazamentos; teste de isolamento para todo handler financeiro |
| NFR-050 | Criptografia em repouso (disco/banco gerenciado) e em trânsito (TLS 1.2+) | 100% |
| NFR-051 | Chaves de Data Protection persistidas e protegidas | Compartilhadas entre instâncias |

## 4. Privacidade (LGPD)

| ID | Requisito | Meta |
|---|---|---|
| NFR-060 | Minimização: coletar apenas dados necessários à finalidade documentada | Revisão por funcionalidade |
| NFR-061 | Exportação de dados (`ExportMyData`) | Disponível em ≤ 24 h após solicitação |
| NFR-062 | Exclusão de conta | Executada após carência (proposta 15 dias); prazos de retenção legais **NEEDS LEGAL VALIDATION** |
| NFR-063 | Analytics sem valores financeiros nem textos livres | Verificado por revisão do esquema de eventos |
| NFR-064 | Dados preferencialmente hospedados no Brasil | Dependente de D7 |
| NFR-065 | Registro de subprocessadores (gateway, e-mail, hospedagem, IA) | Mantido em `12-lgpd.md` |

## 5. Acessibilidade e usabilidade

| ID | Requisito | Meta |
|---|---|---|
| NFR-080 | WCAG 2.2 nível AA | Auditoria automatizada (axe) no CI + revisão manual por release |
| NFR-081 | Navegação completa por teclado | 100% dos fluxos principais |
| NFR-082 | Informação nunca transmitida apenas por cor | 100% |
| NFR-083 | Responsivo de 320 px a 1920 px | Sem rolagem horizontal fora de tabelas |
| NFR-084 | Tarefa "lançar despesa" | ≤ 15 s para usuário recorrente, ≤ 4 campos obrigatórios |
| NFR-085 | Onboarding | Concluível em ≤ 10 min |

## 6. Internacionalização

| ID | Requisito | Meta |
|---|---|---|
| NFR-100 | Todo texto de UI via `IStringLocalizer`/resources | 0 strings hard-coded em componentes |
| NFR-101 | Formatação de moeda, data e número por cultura (pt-BR padrão) | — |
| NFR-102 | Moeda armazenada junto ao valor (`Money`) e por workspace | Preparado para multi-moeda futura |
| NFR-103 | Fuso horário por workspace | "Hoje" calculado no fuso do workspace |

## 7. Observabilidade

| ID | Requisito | Meta |
|---|---|---|
| NFR-120 | Logs estruturados com `CorrelationId`, `WorkspaceId` (quando aplicável), sem dados sensíveis | 100% das requisições |
| NFR-121 | Tracing distribuído via OpenTelemetry (HTTP, EF Core, jobs, gateways) | — |
| NFR-122 | Métricas técnicas (latência, erros, filas, webhooks) e de negócio (trials, conversões, falhas de pagamento) | Dashboards definidos em `22-observability.md` |
| NFR-123 | Health checks `/health/live` e `/health/ready` (banco, storage de jobs) | — |
| NFR-124 | Error tracking com alertas | Alerta em ≤ 5 min para taxa de erro > 2% |

## 8. Escalabilidade

| ID | Requisito | Meta |
|---|---|---|
| NFR-140 | Suportar 10 mil workspaces ativos e 500 usuários simultâneos sem mudança arquitetural | Teste de carga antes do lançamento |
| NFR-141 | App stateless exceto circuitos Blazor; escalar horizontalmente com sticky sessions | — |
| NFR-142 | Índices compostos iniciando por `workspace_id` em tabelas financeiras | 100% |
| NFR-143 | Trabalho pesado (projeções em massa, insights, importações, e-mails) em jobs assíncronos | — |
| NFR-144 | Cache apenas com medição que o justifique | ADR obrigatório para Redis |

## 9. Manutenibilidade e qualidade

| ID | Requisito | Meta |
|---|---|---|
| NFR-160 | Regras de dependência entre camadas verificadas por testes de arquitetura | 100% no CI |
| NFR-161 | Cobertura de testes dos engines de cálculo | ≥ 90% de linhas e 100% dos cenários documentados |
| NFR-162 | Cobertura geral de Application | ≥ 75% |
| NFR-163 | Build com warnings tratados como erro e nullable habilitado | — |
| NFR-164 | Migrations revisáveis e reversíveis quando possível | — |
| NFR-165 | Engines versionados (`EngineVersion`) e resultados reproduzíveis | Mesmos inputs → mesmos outputs |
| NFR-166 | Documentação atualizada no mesmo PR da funcionalidade | Definition of Done |

## 10. Exatidão financeira

| ID | Requisito | Meta |
|---|---|---|
| NFR-180 | Dinheiro em `decimal`/`numeric(19,4)`; nunca ponto flutuante | Teste de arquitetura |
| NFR-181 | Soma das parcelas = valor total, ao centavo | Propriedade testada |
| NFR-182 | Saldo de conta recalculável a partir do histórico | Rotina de verificação de consistência |
| NFR-183 | Toda projeção acompanha trilha de explicação | 100% das saídas de engine |

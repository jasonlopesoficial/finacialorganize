# IMPLEMENTATION PLAN — Controle de Execução

> **Arquivo de controle entre sessões do Claude Code.** Leia após o `CLAUDE.md` no início de cada sessão.
> Última atualização: 2026-10-01 · Responsável pela atualização: quem executar a tarefa.

## Legenda de status

| Status | Significado |
|---|---|
| `TODO` | Não iniciada |
| `IN PROGRESS` | Em execução (no máximo **uma** tarefa por vez, salvo trabalho paralelo explícito) |
| `BLOCKED` | Impedida — a coluna *Notes* deve dizer o motivo e a decisão/tarefa que desbloqueia |
| `DONE` | Concluída segundo a Definition of Done do `CLAUDE.md` (código, migration, testes verdes, docs atualizadas) |

## Regras de atualização

1. Ao iniciar uma tarefa: mudar para `IN PROGRESS` e registrar a data em *Notes*.
2. Ao concluir: mudar para `DONE` somente com `dotnet build` e `dotnet test` verdes; registrar em *Notes* a data e o(s) commit(s).
3. Se surgir bloqueio: `BLOCKED` + motivo + referência (ex.: `D1`, `T-057`). Não pular silenciosamente para outra fase.
4. Novas tarefas recebem o próximo ID livre dentro da faixa da fase; IDs nunca são reutilizados.
5. Mudança de escopo ou decisão arquitetural → atualizar `docs/ANALYSIS.md`/ADR e citar aqui.
6. Ordem de execução: respeitar *Dependencies*. Trabalhar verticalmente (um módulo completo por vez).
7. Commits em Conventional Commits, pequenos, somente quando o usuário autorizar.

## ▶ Próxima tarefa recomendada

**Fases 0 a F3 concluídas (2026-10-02)**, exceto T-057/T-058 (BLOCKED por D1). Fases F4 a F8 entregues. Próxima: **T-090 — Orçamento (Fase F9)**.

## Decisões que bloqueiam tarefas (ver `docs/ANALYSIS.md`)

| Decisão | Bloqueia | Situação |
|---|---|---|
| D1 Gateway de pagamento | T-057, T-058, T-151 | Pendente |
| D2 Unidade de cobrança | T-050 | **Resolvida** em 2026-10-02: por Workspace (pagador = Owner) |
| D3 Licença Syncfusion | Deploy em produção (T-158) | Pendente — desenvolvimento local permitido (verificar termos de trial/community) |
| D5 Jobs (Hangfire) | T-027 | **Resolvida** em 2026-10-01 (spike verde, ver ADR-009) |
| D7 Cloud | T-158 | Pendente |
| D8 Provedor de e-mail | T-152 | Pendente — dev usa SMTP local |
| D10 Plano Familiar | T-045 | **Resolvida** em 2026-10-02: mesmo preço, 6 membros |

---

## Phase D — Documentação inicial

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-001 | D | Análise do produto, lacunas e decisões | DONE | — | `docs/ANALYSIS.md` | — | 2026-10-01 |
| T-002 | D | Memória do projeto | DONE | T-001 | `CLAUDE.md` | — | 2026-10-01 |
| T-003 | D | Documentação de produto, arquitetura, domínio, banco, API, segurança, LGPD, billing, engines, testes, deploy, glossário, riscos, benchmark | DONE | T-001 | `docs/00-…30-*.md`, `README.md`, `ARCHITECTURE.md`, `CONTRIBUTING.md`, `SECURITY.md` | — | 2026-10-01 |
| T-004 | D | ADRs iniciais | DONE | T-003 | `docs/adr/ADR-0xx-*.md`, `docs/28-adr-index.md` | — | 2026-10-01 |
| T-005 | D | Roadmap, backlog e plano de implementação | DONE | T-003 | `docs/25-roadmap.md`, `docs/26-backlog.md`, `docs/IMPLEMENTATION-PLAN.md` | — | 2026-10-01 · 114 histórias |

## Phase 0 — Fundação técnica (EPIC-024 · FIN-102, FIN-103, FIN-104, FIN-106)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-010 | 0 | Criar solução `.slnx` com `FinancialApp.Domain`, `.Application`, `.Infrastructure`, `.Web` e `tests/FinancialApp.UnitTests`, `.IntegrationTests`, `.ArchitectureTests`; referências conforme `CLAUDE.md` §3 | DONE | — | `FinancialApp.slnx`, `src/*/*.csproj`, `tests/*/*.csproj` | `dotnet build` | DONE 2026-10-01 · commit 6d3094c |
| T-011 | 0 | `global.json` (SDK 10.0.300, `rollForward: latestFeature`), `Directory.Build.props` (net10.0, `Nullable=enable`, `ImplicitUsings`, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`), `Directory.Packages.props` (Central Package Management), `.editorconfig`, `.gitignore`, `.gitattributes` | DONE | T-010 | `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.gitignore`, `.gitattributes` | `dotnet build` sem warnings | DONE 2026-10-01 · 6d3094c. `AnalysisLevel=latest` (não `latest-recommended`, que gerava ruído em testes); testes via Microsoft Testing Platform (`global.json`), exigência do SDK 10 |
| T-012 | 0 | `git init`, branch `main`, primeiro commit `chore: bootstrap solution` | DONE | T-011 | — | — | DONE 2026-10-01 · autorizado ao iniciar a Fase 0; commits 368a9d6 (docs) e 6d3094c |
| T-013 | 0 | Docker Compose com `postgres:17` (volume nomeado, healthcheck) e `.env.example`; serviço `app` com profile opcional | DONE | T-010 | `docker-compose.yml`, `.env.example` | `docker compose up -d postgres` saudável | DONE 2026-10-01 · postgres saudável via compose; Dockerfile fica na T-028 |
| T-014 | 0 | Projeto Web como Blazor Web App, render mode Interactive Server global; páginas de Identity reservadas a Static SSR; layout base | DONE | T-010 | `src/FinancialApp.Web/Program.cs`, `Components/App.razor`, `Components/Routes.razor`, `Components/Layout/*` | Smoke test `WebApplicationFactory` (GET `/` = 200) | DONE 2026-10-01 · Interactive Server global; layout `MainLayout` com SfSidebar (Over + deslocamento por CSS próprio, verificado em 1280px e 390px); páginas pt-BR; smoke tests com `FinancialAppFactory`. Bootstrap do template removido |
| T-015 | 0 | Instalar Syncfusion Blazor (pacotes por componente), tema base, registro da licença via variável `SYNCFUSION_LICENSE_KEY` | DONE | T-014 | `Program.cs`, `Components/App.razor`, `Directory.Packages.props` | Página de demonstração renderiza `SfButton`/`SfGrid` | DONE 2026-10-01 · Syncfusion 35.1.37 (pacotes individuais), tema `fluent2`, licença via `SYNCFUSION_LICENSE_KEY` (opcional em dev). Setup conferido na doc oficial (Context7) |
| T-016 | 0 | Design System base: tokens CSS (cores, tipografia, espaçamentos), `AppShell` com `SfSidebar`, componentes `EmptyState`, `MoneyText`, `PageHeader`, `LoadingSkeleton` | DONE | T-015 | `src/FinancialApp.Web/Components/DesignSystem/*`, `wwwroot/css/tokens.css` | bUnit para `MoneyText` (formatação pt-BR) | DONE 2026-10-01 · `tokens.css` (claro/escuro), `PageHeader`, `EmptyState`, `MoneyText`/`MoneyFormatter`, `LoadingSkeleton` (SfSkeleton). `AppShell` = `MainLayout`. bUnit em UnitTests |
| T-017 | 0 | Building blocks de Domain: `Entity`, `AggregateRoot`, `IDomainEvent`, `IWorkspaceOwned`, `ISoftDeletable`, `IAuditable`, `Money`, `Rate` (fração + periodicidade), `YearMonth`, `Guard` | DONE | T-010 | `src/FinancialApp.Domain/Common/*` | `MoneyTests`, `RateTests`, `YearMonthTests` (arredondamento AwayFromZero, moedas diferentes) | DONE 2026-10-01 · b0026d5. `Result`/`Error` movidos para `Domain/Common` (shared kernel) |
| T-018 | 0 | Building blocks de Application: `Result`, `Result<T>`, `Error`, `ErrorType`, `ICommandHandler`, `IQueryHandler`, decorator de validação (FluentValidation), `ICurrentUser`, `ITenantContext`, `IAuditService`, uso de `TimeProvider` | DONE | T-017 | `src/FinancialApp.Application/Common/*` | `ResultTests`, `ValidationDecoratorTests` | DONE 2026-10-01 · df1733e |
| T-019 | 0 | `AppDbContext` + Npgsql; convenções: snake_case, `decimal` → `numeric(19,4)`, `DateOnly` → `date`, `DateTimeOffset` → `timestamptz`, `xmin` como concurrency token, Guid v7; filtro global automático para `IWorkspaceOwned` e `ISoftDeletable` | DONE | T-018, T-013 | `src/FinancialApp.Infrastructure/Persistence/AppDbContext.cs`, `Persistence/Conventions/*`, `DependencyInjection.cs` | Teste de integração verifica tipos das colunas geradas | DONE 2026-10-01 · filtros nomeados do EF Core 10 (`Tenant`, `SoftDelete`); interceptors de tenant (fail closed) e auditoria/soft delete; `TenantContext` por escopo. Testes de isolamento com entidade real ficam para F2 (primeira entidade `IWorkspaceOwned`) |
| T-020 | 0 | Tabelas transversais: `outbox_messages`, `audit_logs`, `data_protection_keys`; primeira migration `Initial` | DONE | T-019 | `Persistence/Migrations/*`, `Persistence/Configurations/*` | Migration aplica em container limpo | DONE 2026-10-01 · migration `Initial` (audit.audit_logs, infra.outbox_messages, infra.data_protection_keys). `AuditLog` ficou em Infrastructure/Auditing (registro técnico, não agregado) |
| T-021 | 0 | Infra de testes de integração: fixture Testcontainers PostgreSQL, `WebApplicationFactory` customizada, `Respawn`/reset por teste, builders de dados | DONE | T-020 | `tests/FinancialApp.IntegrationTests/Infrastructure/*` | Teste "banco sobe e migra" | DONE 2026-10-01 · `PostgresFixture` (Testcontainers postgres:17 + Respawn) como AssemblyFixture; WebApplicationFactory entra na T-014 |
| T-022 | 0 | Testes de arquitetura: dependências entre camadas; proibição de `DateTime.Now/UtcNow`, `float`/`double` em propriedades monetárias, `IgnoreQueryFilters` fora da allowlist, referência ao `DbContext` em `Web/Components` | DONE | T-019 | `tests/FinancialApp.ArchitectureTests/*` | A própria suíte | DONE 2026-10-01 · NetArchTest (camadas) + Mono.Cecil (IL: relógio do sistema, IgnoreQueryFilters) + reflexão (float/double no Domain). Já detectou `DateTime.Now` no template |
| T-023 | 0 | Observabilidade: OpenTelemetry (traces, métricas, logs, exportador OTLP configurável), middleware de `CorrelationId`, redaction de dados sensíveis, `/health/live` e `/health/ready` (PostgreSQL) | DONE | T-014, T-019 | `src/FinancialApp.Web/Observability/*`, `Program.cs` | Teste: log de requisição sem campos sensíveis; health = Healthy | DONE 2026-10-01 · OTel (traces/métricas/logs; OTLP só com `OTEL_EXPORTER_OTLP_ENDPOINT`), `CorrelationIdMiddleware` (valida formato), `/health/live` e `/health/ready` (DbContext check, só status). Redaction formal (`Microsoft.Extensions.Compliance`) adiada para F1, quando houver dados pessoais em log |
| T-024 | 0 | API base: Minimal APIs com versionamento `/api/v1`, OpenAPI nativo, ProblemDetails, mapeamento `Result` → HTTP | DONE | T-018, T-014 | `src/FinancialApp.Web/Api/*` | Teste de mapeamento de cada `ErrorType` | DONE 2026-10-01 · grupo fixo `/api/v1` (sem Asp.Versioning, conforme ADR-011), `ResultHttpExtensions` (ProblemDetails com `code` e `correlationId`; `Failure` não expõe detalhe interno), `/openapi/v1.json` fora de Production. Erros em `/api` nunca caem nas páginas do Blazor. UI de documentação (Scalar) segue NEEDS VALIDATION |
| T-025 | 0 | Baseline de segurança: HTTPS/HSTS, headers (CSP, X-Content-Type-Options, Referrer-Policy, frame-ancestors), antiforgery, Rate Limiter nativo, Data Protection com chaves no banco | DONE | T-020 | `src/FinancialApp.Web/Security/*` | Teste de presença dos headers | DONE 2026-10-01 · middleware próprio de headers (decisão: sem NetEscapades); CSP com nonce por requisição para o import map, `script-src` sem unsafe-inline; validada no navegador com 0 violações (Report-Only por padrão, **aplicada** em Development). Rate limiter nativo com políticas do §10 e 429 em ProblemDetails; Data Protection no PostgreSQL. Pendentes: criptografia das chaves em repouso (D7), ForwardedHeaders (deploy), `style-src unsafe-inline` do Syncfusion |
| T-026 | 0 | Outbox: gravação de eventos de domínio no `SaveChanges`, processador com retentativas, handlers idempotentes | DONE | T-020 | `Infrastructure/Outbox/*` | Integração: evento gravado na mesma transação; reprocessamento não duplica | DONE 2026-10-01 · nome estável por `[DomainEventName]`; interceptor grava eventos na mesma transação; `OutboxProcessor` com `FOR UPDATE SKIP LOCKED`, tenant do evento no escopo, backoff exponencial, `outbox_handler_runs` evita reexecutar handler concluído (entrega pelo menos uma vez). Teste do interceptor com agregado real fica para F2 (primeiro agregado) |
| T-027 | 0 | Spike + adoção de Hangfire com storage PostgreSQL (compatibilidade com .NET 10), dashboard protegido por `PlatformAdmin`; job de processamento do outbox | DONE | T-026 | `Infrastructure/Jobs/*` | Integração: job agendado executa | DONE 2026-10-01 · Hangfire validado em .NET 10 (D5 resolvida); outbox em `OutboxWorker` (latência de segundos) em vez de job Hangfire — ver atualização no ADR-009; job `outbox-cleanup`; painel só em Development (local). Newtonsoft.Json vulnerável fixado em 13.0.4 |
| T-028 | 0 | Dockerfile multi-stage (usuário não root) | DONE | T-014 | `src/FinancialApp.Web/Dockerfile`, `.dockerignore` | `docker build` | DONE 2026-10-01 · multi-stage, restore em camada própria, usuário `app` (uid 1654), só temas fluent2 (784 MB → 452 MB). Validado com compose: health live/ready, página pt-BR. `GSS Encryption Mode=Disable` evita erro de Kerberos do Npgsql. Aviso "https port" esperado (TLS no proxy). Futuro: imagem chiseled |
| T-029 | 0 | CI GitHub Actions: restore, build, unit, integration (Testcontainers), architecture, `dotnet list package --vulnerable`, build da imagem | DONE | T-021, T-022, T-028 | `.github/workflows/ci.yml` | Pipeline verde | DONE 2026-10-01 · `.github/workflows/ci.yml` (restore com auditoria NuGet, build Release, unit/arquitetura/integração, pacotes vulneráveis incl. transitivos, build da imagem com cache). Validado com actionlint e reproduzido localmente; **ainda não executado no GitHub** (repositório remoto inexistente) |

## Phase F1 — Identity (EPIC-001 · FIN-001–FIN-007, FIN-091, FIN-105)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-030 | F1 | `AuditLog` + `IAuditService` (imutável, sem dados sensíveis) | DONE | T-020 | `Domain/Auditing/*`, `Infrastructure/Auditing/*` | Unit + integração | DONE 2026-10-02 · `AuditService` grava em escopo próprio (falhas também ficam registradas), `AuditSanitizer` mascara chaves sensíveis, `IRequestContext` (IP/UA/correlação; nulo em circuito interativo), `AuditActions` com nomes estáveis. Entidade continua em `Infrastructure/Auditing` |
| T-031 | F1 | `ApplicationUser` + Identity stores no `AppDbContext` (schema `identity`), política de senha (12+, lista de senhas comuns), lockout 5/15 min, e-mail confirmado obrigatório | DONE | T-030 | `Infrastructure/Identity/*`, migration `Identity` | Integração: políticas aplicadas | DONE 2026-10-02 · `AppDbContext` herda `IdentityDbContext` (sobrecarga completa, Guid + passkeys v3), tabelas em `identity.*`; senha 12+ sem regras de composição, lista NCSC embutida e bloqueio de senha com o e-mail; lockout 5/15 min; tokens: confirmação 24 h (provedor próprio) e reset 1 h; cookie `__Host-` (SameAsRequest só em Development); revalidação 5 min; `ICurrentUser` via HttpContext ou circuito. Doc 11 corrigido (10 → 12 caracteres) |
| T-032 | F1 | `IEmailSender` + templates (Razor/HTML) pt-BR + adaptador SMTP local | DONE | T-031 | `Application/Abstractions/Email/*`, `Infrastructure/Email/*`, `Infrastructure/Email/Templates/*` | Unit: render de template | DONE 2026-10-02 · `IEmailSender` (Application) + `SmtpEmailSender` (MailKit); template Razor único `ActionEmail` renderizado com `HtmlRenderer` + versão texto; `AccountEmails` (confirmação, aviso de cadastro existente, reset, senha alterada, bloqueio, troca de e-mail). Envio inline, sem persistir tokens em fila. Mailpit no compose (`financialapp-mailpit`, UI :8025). Teste SMTP real com Mailpit temporário. D8 segue pendente para produção |
| T-033 | F1 | Cadastro (Static SSR) com aceite de termos e `ConsentRecord` | DONE | T-031, T-032 | `Web/Components/Account/Pages/Register.razor`, `Domain/Privacy/ConsentRecord.cs` | Integração: cadastro, e-mail duplicado neutro, consentimento gravado | DONE 2026-10-02 · `RegistrationService`: usuário + aceites (Termos, Privacidade) na mesma transação; e-mail existente → resposta neutra + aviso (ou novo link se não confirmado); auditoria após commit. `ConsentRecord` (identity.consent_records), `AcceptLegalDocuments`/`GetPendingLegalDocuments`, `IAppDbContext`. Páginas de conta em Static SSR com `AccountLayout`; app exige login (`[Authorize]` em Pages). Páginas legais provisórias marcadas NEEDS LEGAL VALIDATION. Rate limit de autenticação só em POST. Reaceite de nova versão (FIN-091) fica para T-035 (checagem no login) |
| T-034 | F1 | Verificação de e-mail + bloqueio de acesso sem confirmação | DONE | T-033 | `Web/Components/Account/Pages/ConfirmEmail.razor` | Integração: token expirado/reutilizado | DONE 2026-10-02 · `ConfirmEmail` (confirmado / já confirmado / inválido-expirado com 400; usuário inexistente = link inválido), `ResendEmailConfirmation` neutro com rate limit. Testes: uso único auditado, link adulterado, link expirado (validade reduzida por configuração: o provedor de token do Identity não usa TimeProvider), reenvio neutro. Bloqueio de acesso sem confirmação é garantido no login (T-035) |
| T-035 | F1 | Login/logout, lockout, rate limiting por IP, AuditLog de sucesso/falha | DONE | T-034 | `Web/Components/Account/Pages/Login.razor` | Integração: bloqueio após 5 falhas; mensagem genérica | DONE 2026-10-02 · `LoginService`: bloqueio 5/15 min com alerta único por e-mail, mensagem genérica, hash fictício para e-mail inexistente, "não confirmado" só revelado com senha certa; auditoria de sucesso/falha/bloqueio/logout; `returnUrl` só interno; rate limit 10/min por IP (POST). Logout POST com antiforgery. Reaceite de termos (FIN-091) via `LegalConsentGate` em toda página + `/Account/AcceptTerms`. Validado no navegador (cadastro → e-mail no Mailpit → confirmação → login → painel). Corrigido envenenamento de link por cabeçalho Host (`App:PublicBaseUrl`) |
| T-036 | F1 | Recuperação de senha + invalidação de sessões (security stamp) | DONE | T-035 | `Web/Components/Account/Pages/ForgotPassword.razor`, `ResetPassword.razor` | Integração | DONE 2026-10-02 · `PasswordRecoveryService`: pedido neutro (conta inexistente ou não confirmada não recebe e-mail), link com userId (sem redigitar e-mail), token 1 h de uso único, troca do security stamp encerra outras sessões, libera bloqueio, aviso "senha alterada" e auditoria. Testes cobrem sessão em outro dispositivo, reuso, expiração e desbloqueio |
| T-037 | F1 | 2FA TOTP + códigos de recuperação | DONE | T-035 | `Web/Components/Account/Pages/Manage/*` | Integração | DONE 2026-10-02 · `TwoFactorService` + páginas em `Account/Manage` (perfil, 2FA, ativar com QR SVG via QRCoder, desativar, novos códigos, trocar autenticador) e `LoginWith2fa`/`LoginWithRecoveryCode`. Códigos de recuperação guardados como **hash** (`HashedRecoveryCodeUserStore`; o Identity grava em texto puro). Sessão atual renovada após mudanças de 2FA (defeito do template exposto pela revalidação de 5 min). Testes com TOTP RFC 6238 próprio. Pendente: chave do autenticador em texto puro (criptografia de coluna, doc 11 §12) |
| T-038 | F1 | Alterar e-mail (confirmação no novo, aviso no antigo) e senha | DONE | T-035 | `Web/Components/Account/Pages/Manage/*` | Integração + AuditLog | DONE 2026-10-02 · `AccountSettingsService`: senha exige a atual, encerra outras sessões e renova a atual, aviso por e-mail; e-mail só muda após confirmação no novo endereço (nome de usuário acompanha), aviso ao antigo com endereço mascarado, pedido para endereço em uso é neutro; auditoria de pedido e alteração |
| T-039 | F1 | Revalidação periódica do circuito Blazor (`RevalidatingServerAuthenticationStateProvider`) | DONE | T-035 | `Web/Identity/*` | Integração | DONE 2026-10-02 · implementado na T-031 (`IdentityRevalidatingAuthenticationStateProvider`, intervalo de 5 min, padrão do template oficial) + `UserCircuitHandler`. Encerramento de sessão testado no cookie (T-036/T-038); **sem teste automatizado do circuito interativo** — exige Playwright (EPIC-024, estratégia de testes) |

## Phase F2 — Workspace e Tenant (EPIC-002 · FIN-008–FIN-012, FIN-103)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-040 | F2 | Domain: `Workspace` (Individual/Family, fuso, moeda), `WorkspaceMember`, `WorkspaceRole`, `Invitation` | DONE | T-017 | `Domain/Workspaces/*` | Unit: invariantes (Owner único, Individual sem convites) | DONE 2026-10-02 · `Workspace` (agregado com membros), `WorkspaceMember` e `Invitation` (IWorkspaceOwned), regras BR-WS/BR-MEM/BR-INV; schema `tenancy` com Owner único, convite pendente único e hash único como constraints. Eventos `WorkspaceCreated`/`WorkspaceMemberRemoved` com `IWorkspaceEvent` (corrige outbox sem workspace para agregados que não são IWorkspaceOwned). Interceptor do outbox agora testado com agregado real (pendência da T-026) |
| T-041 | F2 | `ITenantContext` (HTTP + circuito), preferência de workspace atual, revalidação de associação | DONE | T-040, T-039 | `Infrastructure/Tenancy/*`, `Web/Tenancy/*` | Integração: membro removido perde acesso | DONE 2026-10-02 · `WorkspaceSelector` (preferência `LastWorkspaceId` revalidada contra associação ativa), `TenantResolutionMiddleware` (HTTP) e `TenantCircuitHandler` (circuito), `GET /api/v1/me/context`. `IWorkspaceDirectory` é o único código que ignora o filtro de tenant (allowlist). Membro removido nunca é selecionado (testado) |
| T-042 | F2 | Isolamento: global filter, `WorkspaceGuardInterceptor`, FKs compostas `(workspace_id, id)`, base `TenantIsolationTestBase` | DONE | T-041 | `Infrastructure/Persistence/Interceptors/*`, `tests/FinancialApp.IntegrationTests/Tenancy/*` | Leitura e gravação cruzadas rejeitadas | DONE 2026-10-02 · `TenantIsolationTests` (leitura só do tenant atual, busca por id alheio vazia, sem tenant nada visível, gravação/alteração cruzada rejeitadas). Interceptor aceita inclusões filhas apenas de workspace criado na mesma gravação. FKs compostas entram com a primeira referência entre entidades financeiras (F4), já exigidas pela T-048 |
| T-043 | F2 | Políticas de autorização por papel (matriz RBAC de `11-security.md`) | DONE | T-041 | `Application/Authorization/*`, `Web/Authorization/*` | Unit por papel × operação | DONE 2026-10-02 · `Permission` + `RolePermissions` (matriz de 06-business-rules) + `[RequiresPermission]` nos casos de uso; decorator de autorização (antes da validação) consulta o papel no banco a cada operação, então remoção vale imediatamente. Regras finas (BR-MEM-008) ficam nos handlers |
| T-044 | F2 | Fluxo "Escolha Individual/Familiar" + criação do workspace | DONE | T-042, T-034 | `Application/Workspaces/CreateWorkspace/*`, `Web/Components/Pages/Onboarding/ChooseWorkspaceType.razor` | Integração | DONE 2026-10-02 · `CreateWorkspaceCommand` (BR-WS-004: 1 Individual + 1 Family como Owner), `/onboarding/workspace` (Static SSR), `WorkspaceGate` no layout, preferência gravada. Evento `WorkspaceCreated` no outbox. Categorias padrão (FIN-034) e etapa de assinatura entram em F5/F3 via esse evento |
| T-045 | F2 | Convites: enviar, aceitar, revogar, expirar (7 dias), limite de membros | DONE | T-044, T-032 | `Application/Workspaces/Invitations/*`, `Web/Components/Pages/Workspace/Members.razor` | Integração: e-mail divergente, expirado, limite | DONE 2026-10-02 · enviar/reenviar/revogar/aceitar (link ou lista no onboarding), token 256 bits com hash SHA-256, 7 dias, uso único, e-mail igual e confirmado, limite de 6 com pendentes, 20/dia, Admin só pelo Owner, cadastro com e-mail do convite travado. Aceite grava no tenant de quem convidou (`IWorkspaceScopeRunner`). Corrigidos: Ids marcados `ValueGeneratedNever` (EF emitia UPDATE para membro novo) e `AccountLinks` sem depender do NavigationManager fora do Blazor. Expiração por job: pendente (hoje expira ao consultar/enviar) |
| T-046 | F2 | Gerenciar papéis e remover membros | DONE | T-045 | `Application/Workspaces/Members/*` | Integração + AuditLog | DONE 2026-10-02 · `ChangeMemberRole`/`RemoveMember` com regras BR-MEM-005/006/007, página `/workspace/membros` (interativa). Remoção corta o acesso na operação seguinte, mesmo com circuito aberto (testado). Registros do membro permanecem |
| T-047 | F2 | Seletor de workspace | DONE | T-041 | `Web/Components/Layout/WorkspaceSwitcher.razor` | bUnit + integração | DONE 2026-10-02 · `WorkspaceSwitcher` no topo (select nativo acessível + "Criar novo espaço"); troca grava preferência e recarrega para circuito novo. Teste de integração (troca válida e recusa de workspace alheio); sem bUnit (componente depende do circuito). Fluxo F2 validado no navegador: onboarding → espaço familiar → membros → convite (e-mail no Mailpit) |
| T-048 | F2 | Teste de arquitetura: toda entidade `IWorkspaceOwned` com filtro e configuração de FK composta | DONE | T-042 | `tests/FinancialApp.ArchitectureTests/TenancyRules.cs` | A própria suíte | DONE 2026-10-02 · `TenancyRules` inspeciona o modelo do EF (sem banco): filtro de tenant em toda entidade IWorkspaceOwned, WorkspaceId indexado e FKs entre entidades de workspace com WorkspaceId |

## Phase F3 — Billing com FakePaymentGateway (EPIC-003 · FIN-014–FIN-020)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-050 | F3 | Domain: `Subscription` (máquina de estados Trialing/Active/PastDue/Suspended/Canceled/Expired e datas), `Payment`, `PaymentEvent`, `StoredPaymentMethod` (brand, last4, validade) | DONE | T-040 | `Domain/Billing/*` | Unit: todas as transições válidas/ inválidas | DONE 2026-10-02 · `Subscription` (máquina de estados de 13-subscription-billing §4 com guarda de evento fora de ordem, acesso Full/ReadOnly/Blocked, lembretes de trial idempotentes), `SubscriptionStatusChange`, `Payment`, `PaymentEvent` (inbox). Schema `billing` com uma assinatura vigente por workspace e **primeiras FKs compostas** (workspace_id, id). Simplificação: sem `billing_customer` separado no MVP (ids do gateway na assinatura) |
| T-051 | F3 | Porta `IPaymentGateway` + `FakePaymentGateway` + componente de tokenização simulada | DONE | T-050 | `Application/Abstractions/Payments/*`, `Infrastructure/Payments/Fake/*` | Unit | DONE 2026-10-02 · `IPaymentGateway` com eventos canônicos; `FakePaymentGateway` (cartões de teste por token, webhooks assinados HMAC-SHA256). `Payments:Provider` diferente de Fake falha na inicialização (D1). "Tokenização" simulada = escolher cartão de teste: nenhum PAN/CVV digitado ou trafegado |
| T-052 | F3 | Termos da assinatura + início do trial | DONE | T-051, T-044 | `Application/Billing/Subscriptions.cs`, `Web/Components/Pages/Billing/SubscriptionPage.razor` | Integração | DONE 2026-10-02 · FIN-014/015. Trial de 30 dias com cartão tokenizado (escolha de cartão de teste), aceite dos termos obrigatório, um trial por pessoa (Owner), idempotência no gateway por workspace |
| T-053 | F3 | Gate de acesso por estado da assinatura (completo / somente leitura / bloqueado) | DONE | T-052 | `Application/Common/Authorization/*`, `Web/Components/Layout/SubscriptionGate.razor` | Integração por estado | DONE 2026-10-02 · Verificado no decorator de autorização a cada operação (`SubscriptionPermissions`), não só na UI. Sem assinatura = bloqueado (redireciona para /assinatura); suspensa = somente leitura; banners por estado |
| T-054 | F3 | Endpoint de webhook + inbox `payment_events` (único por provider+event id) + processamento assíncrono | DONE | T-052, T-027 | `Web/Billing/PaymentWebhookEndpoints.cs`, `Infrastructure/Billing/*` | Integração: duplicado, fora de ordem, assinatura inválida | DONE 2026-10-02 · FIN-016. Inbox guarda o evento canônico verificado; `PaymentEventWorker` (poll 3 s) aplica no escopo do workspace em transação única com `SKIP LOCKED`; inválido/fora de ordem → `Ignored` com motivo; falha técnica → até 8 tentativas e `Failed`. Simulador do gateway na página /assinatura (só Development + Fake). Reconciliação periódica (§7.3) fica para T-057 (depende de `GetSubscriptionAsync` do gateway real) |
| T-055 | F3 | Jobs de dunning e e-mails de trial (7/3/1 dias) idempotentes | DONE | T-054 | `Infrastructure/Jobs/Billing/*`, `Application/Billing/BillingNotifications.cs`, `Web/Billing/BillingEmails.cs` | Integração com `FakeTimeProvider` | DONE 2026-10-02 · FIN-019/020. Job diário 09:00 (Brasília): lembretes 7/3/1, PastDue+7 → Suspended, Suspended+30 → Expired (cancela no gateway), Canceled após o acesso → Expired. Regras no aggregate (`RunDailyCheck`); prazos em `Billing:*`. E-mails pelo outbox. Lembretes D+3/D+14 do dunning ficam para a decisão de produto (§6 NEEDS DECISION) |
| T-056 | F3 | Página de assinatura: status, histórico, trocar cartão, cancelar | DONE | T-054 | `Web/Components/Pages/Billing/Subscription.razor` | bUnit + integração (Member não vê cobrança) | DONE 2026-10-02 · FIN-017/018. Feito antes de T-054 (o webhook só alimenta o histórico). Member/Viewer veem só o estado |
| T-057 | F3 | Adaptador do gateway real (pesquisa em docs oficiais, sandbox) | BLOCKED | T-051 | `Infrastructure/Payments/<Provider>/*` | Contrato + sandbox | Bloqueado por D1. Não inventar endpoints |
| T-058 | F3 | Validação E2E no sandbox: trial → cobrança → falha → dunning → suspensão → regularização | BLOCKED | T-057 | `tests/FinancialApp.IntegrationTests/Billing/Sandbox/*` | Manual + automatizado | Bloqueado por D1 |

## Phase F4 — Accounts (EPIC-004 · FIN-021–FIN-024)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-060 | F4 | Domain + Application: `Account` (tipos, saldo inicial, arquivamento), handlers CRUD, validadores, query de saldos | DONE | T-042, T-043 | `Domain/Accounts/*`, `Application/Accounts/*` | Unit | DONE 2026-10-02 · BR-ACC-001..003/008..010. Saldo atual = previsto = saldo inicial até existirem transações (T-073 soma os lançamentos sem mudar o contrato). `WorkspaceClock` dá o "hoje" no fuso do workspace. Sem instituição (catálogo NEEDS VALIDATION) nem responsável no MVP |
| T-061 | F4 | Infra: configuração EF, índices, migration `Accounts` | DONE | T-060 | `Infrastructure/Persistence/Configurations/LedgerConfigurations.cs` | Integração + isolamento | DONE 2026-10-02 · `ledger.accounts` com chave alternativa (workspace_id, id) para as FKs compostas futuras, CHECKs de tipo/status/cor/moeda e índice único `lower(name)` em contas não excluídas (SQL na migration) |
| T-062 | F4 | UI: lista de contas, saldo consolidado, formulário em `SfDialog`, estado vazio | DONE | T-061, T-016 | `Web/Components/Pages/Accounts/*` | bUnit | DONE 2026-10-02 · FIN-021/022 em `/contas`: consolidado disponível e previsto do mês, formulário em `SfDialog`, valor digitado em pt-BR (`MoneyFormatter.TryParse`, unit), arquivar/reativar/excluir com confirmação; ações só para quem gerencia contas. bUnit da página não feito (Syncfusion exige JS interop): coberto por integração dos handlers e validação no navegador |
| T-063 | F4 | API `/api/v1/workspaces/{id}/accounts` + OpenAPI | DONE | T-061, T-024 | `Web/Api/V1/AccountsEndpoints.cs` | Integração: 403 por papel, 404 cross-tenant | DONE 2026-10-02 · Primeira rota com workspace na URL: `TenantResolutionMiddleware` valida a associação e responde 404 para não membro. Enums em texto no JSON |
| T-064 | F4 | Ajuste de saldo e arquivamento | DONE | T-073 | `Application/Accounts/AdjustBalance/*` | Integração | DONE 2026-10-02 · FIN-023/024. Ajuste de saldo cria lançamento pago hoje (`Source = System`) na categoria de sistema de entrada/saída, fora dos totais de receita/despesa e não editável (excluir e ajustar de novo). Conta com lançamentos não é excluída, só arquivada |

## Phase F5 — Categories (EPIC-006 · FIN-034–FIN-036)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-065 | F5 | Domain/Application: `Category` (2 níveis, tipo, essencialidade, sistema), CRUD | DONE | T-042 | `Domain/Categories/*`, `Application/Categories/*` | Unit | DONE 2026-10-02 · FIN-035, BR-CAT-001..005/007. Sem exclusão: só arquivar (arquivar a principal arquiva as filhas; filha só volta com a mãe ativa). Tipo e posição na árvore não mudam. Gerenciar = Owner/Admin (matriz e API §8.6) |
| T-066 | F5 | Seed de categorias padrão na criação do workspace | DONE | T-065, T-044 | `Application/Categories/DefaultCategories.cs` | Integração | DONE 2026-10-02 · FIN-034, catálogo da docs/09 §9 (16 grupos de despesa, 9 de receita e 4 de sistema) com chave estável. Criado na mesma transação do workspace (não pelo outbox: o espaço nunca fica sem categorias). `RestoreDefaultCategories` recria o que falta, idempotente; serve aos espaços criados antes do catálogo |
| T-067 | F5 | UI + API de categorias; arquivamento com remapeamento | DONE | T-066 | `Web/Components/Pages/Categories/*`, `Web/Api/V1/CategoriesEndpoints.cs` | bUnit + integração | DONE 2026-10-02 (parcial) · `/categorias` com despesas/receitas, subcategorias, classe, arquivar/reativar e "criar sugeridas". API §8.6 + `restore-defaults`. Remapeamento ao arquivar entregue na T-071 (mesclar = arquivar movendo) |

## Phase F6 — Transactions (EPIC-005 · FIN-025–FIN-031)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-070 | F6 | Domain: `Transaction` (Income/Expense/Transfer/CardPayment, status, competência, `CreatedByUserId`, soft delete), `Tag` | DONE | T-060, T-065 | `Domain/Transactions/*` | Unit: invariantes, `Overdue` derivado | DONE 2026-10-02 · Receita, despesa e transferência (duas pontas, `TransferGroupId`); `Overdue` derivado; `DueDate` preservado ao pagar; competência separada; responsável (`ResponsibleMemberId`, padrão = membro de quem registra); `Tag` com nome normalizado. `CardPayment`/`Refund` só no enum: chegam com cartões (F7). Split e anexos ficam para depois (fora das tarefas da F6) |
| T-071 | F6 | Application: criar/editar/excluir/pagar receita e despesa; transferência com `TransferGroupId` | DONE | T-070 | `Application/Transactions/*` | Unit + integração | DONE 2026-10-02 · FIN-025..028. Criar/editar/pagar/estornar pagamento/cancelar/excluir; transferência altera e exclui as duas pontas juntas; pago com data futura é recusado; conta arquivada e categoria de sistema/arquivada/de outro tipo são recusadas; BR-MEM-008 para Member; auditoria com antes/depois em transação paga (BR-TXN-016). Arquivar categoria agora move lançamentos (resto da T-067) |
| T-072 | F6 | Infra: configuração, índices (`workspace_id, competence_date`), migration | DONE | T-071 | `Infrastructure/Persistence/Configurations/TransactionConfiguration.cs` | Integração + isolamento + concorrência (`xmin`) | DONE 2026-10-02 · `ledger.transactions`, `tags`, `transaction_tags`; FKs compostas para conta, categoria, responsável e tags; CHECK de forma (BR-TXN-003, parte em conta); índices parciais da docs/09. Concorrência via xmin testada (conflito vira `Transaction.ConcurrentChange`) |
| T-073 | F6 | Query de saldos de contas (atual × previsto) | DONE | T-072 | `Application/Accounts/GetBalances/*` | Integração com fixture FIN-022 | DONE 2026-10-02 · `AccountBalances`: uma consulta agregada no banco. Atual = inicial + pagas entre a data do saldo inicial e hoje; previsto do mês = + pagas até o fim do mês + pendentes até o fim do mês (inclusive atrasadas). Fixture da FIN-022 em integração |
| T-074 | F6 | UI: lista com `SfGrid` (paginação/filtro server-side), formulário rápido, contas a pagar/receber | DONE | T-073 | `Web/Components/Pages/Transactions/*` | bUnit + Playwright smoke | DONE 2026-10-02 · `/lancamentos`: navegação por mês, recortes (todos, despesas, receitas, transferências, a pagar, a receber), filtros (situação, conta, categoria com filhas, busca sem acento), totais do recorte, paginação no servidor e formulário em `SfDialog`. **Desvio:** tabela própria em vez de `SfGrid` (paginação/filtro já são do servidor; evita CustomAdaptor). Playwright smoke não automatizado: validado manualmente no contêiner |
| T-075 | F6 | Tags e observações | DONE | T-074 | `Application/Tags/*` | Integração | DONE 2026-10-02 · FIN-031. Até 10 etiquetas por lançamento, criadas pelo nome; excluir etiqueta remove os vínculos; observações até 2.000 caracteres |
| T-076 | F6 | API de transações | DONE | T-072, T-024 | `Web/Api/V1/TransactionsEndpoints.cs` | Integração | DONE 2026-10-02 · `/workspaces/{id}/transactions` (lista com filtros, CRUD, pay/unpay/cancel), `/transfers`, `/tags`, `/accounts/{id}/balance-adjustments` |

## Phase F7 — Credit Cards, Installments, Invoices (EPIC-007 · FIN-037–FIN-042)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-080 | F7 | `InstallmentEngine` puro (divisão, centavos na 1ª parcela, datas por fechamento/vencimento, último dia do mês) | DONE | T-017 | `Domain/Engines/Installments/*` | Unit com fixtures (R$ 100 em 3x; notebook 10x) | DONE 2026-10-02 · `InstallmentEngine` + `InvoiceCycleCalculator` puros, com `EngineVersion` e trilha de explicação; contrato comum dos engines criado (`Domain/Engines/EngineContracts.cs`). Testes com todos os exemplos de BR-BILL-006, FIN-038/039 e BR-INST-003. **Correção:** `Money.Split` arredondava a parcela-base; agora trunca, como manda BR-INST-002 (100 em 7x = 14,32 + 6 × 14,28) |
| T-081 | F7 | Domain: `CreditCard`, `CreditCardInvoice` (estados), `InstallmentPlan`; regra de atribuição de fatura | DONE | T-080, T-070 | `Domain/CreditCards/*` | Unit: compra antes/depois do fechamento | DONE 2026-10-02 · `CreditCard` (só apelido, bandeira e 4 últimos dígitos), `CreditCardInvoice` (só datas do ciclo) e `InstallmentPlan`. Situação, total, pago e saldo transportado das faturas são **calculados** dos lançamentos (sem cache que possa divergir); "Prevista" para faturas futuras. Fatura com vencimento caindo no fechamento (ex.: fecha 28, vence 30 em fevereiro) vai para o mês seguinte |
| T-082 | F7 | Application + Infra: compra à vista/parcelada, faturas sob demanda, migration | DONE | T-081 | `Application/CreditCards/*`, `Infrastructure/Persistence/Configurations/CreditCard*.cs` | Integração + isolamento | DONE 2026-10-02 · FIN-037..039. Compra à vista ou em 2–24x; faturas criadas sob demanda; parcela de compra parcelada só muda descrição/categoria (BR-INST-008); excluir/cancelar uma parcela vale para a compra inteira (estorno de parcelas já faturadas fica com Refund, FIN-043). **Decisão:** competência de compra à vista = data da compra (CLAUDE.md §5 e FIN-038 prevalecem sobre BR-TXN-008); parcelas no mês da fatura (BR-INST-005). Lista de lançamentos passou a filtrar por competência |
| T-083 | F7 | Pagamento de fatura (`CardPayment`, total/parcial) sem dupla contagem; limite disponível | DONE | T-082 | `Application/CreditCards/PayInvoice/*` | Integração: despesas do mês inalteradas após pagamento | DONE 2026-10-02 · FIN-041/042. `CardPayment` sai da conta e não é despesa; parcial deixa saldo que transporta só depois do vencimento (BR-BILL-011); excedente vira crédito. Limite = compras e parcelas futuras − pagamentos. Juros do rotativo não são calculados (BR-BILL-011). Sugestão de registrar rotativo como dívida fica para a Fase F12 |
| T-084 | F7 | UI de cartões e faturas (atual + 12 próximas) + API | DONE | T-083 | `Web/Components/Pages/CreditCards/*`, `Web/Api/V1/CardsEndpoints.cs` | bUnit + integração | DONE 2026-10-02 · FIN-040. `/cartoes` (limite com barra e percentual em texto, fatura atual) e `/cartoes/{id}` (faturas anteriores com movimento, atual e 12 próximas; composição, itens e pagamento). Compra no cartão integrada ao "Novo lançamento" (prévia das parcelas). API `/credit-cards`, `/purchases`, `/invoices/{yyyy-MM}/payments`. bUnit não feito (Syncfusion); integração + validação no contêiner |

## Phase F8 — Recurring (EPIC-009 · FIN-049–FIN-052)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-085 | F8 | `RecurrenceEngine` puro (frequências, dia 31, fim por data/ocorrências) | DONE | T-017 | `Domain/Engines/Recurrence/*` | Unit extensivo | DONE 2026-10-02 · `RecurrenceEngine` puro com fixtures da docs/23 §F5 (dia 31 sem deriva, trimestral, 29/02, semanal a cada 2), fim por data/ocorrências, janela parcial, `CountBefore` para dividir séries |
| T-086 | F8 | `RecurringTransaction` + handlers (criar, editar série "esta e seguintes", encerrar) | DONE | T-085, T-071 | `Domain/Recurring/*`, `Application/Recurring/*` | Unit + integração | DONE 2026-10-02 · FIN-049/051/052, BR-REC-001..010. Editar "todas" (refaz pendentes não-exceção), "esta e as seguintes" (encerra e cria nova série; a partir da 1ª ocorrência a antiga fica vazia e encerrada), "somente esta" (exceção), pausar/retomar sem retroativo, encerrar (cancela pendentes após a data), pular (inclusive futura virtual), excluir. Marca d'água `MaterializedUntil`: ocorrência excluída pelo usuário não volta. Recorrência no cartão materializa só até hoje. Transferência recorrente e valor médio das últimas 3 (BR-REC-005) ficam para a V1 |
| T-087 | F8 | Job de materialização (30 dias) idempotente | DONE | T-086, T-027 | `Infrastructure/Jobs/Recurring/*` | Integração: executar 2x não duplica | DONE 2026-10-02 · FIN-050. Job diário 00:30 (Brasília); horizonte = fim do mês seguinte (BR-REC-003; a FIN-050 fala em 30 dias, a regra é mais abrangente); idempotente por marca d'água + índice único (regra, data). **Correção transversal:** cada caso de uso começa com o rastreamento do DbContext limpo (`IUnitOfWorkReset` no `ScopedExecutionGate`): no Blazor o contexto vive o circuito inteiro e guardava entidades velhas ou mudanças de comandos que falharam |
| T-088 | F8 | UI de recorrências | DONE | T-086 | `Web/Components/Pages/Recurring/*` | bUnit | DONE 2026-10-02 · `/recorrencias` (totais fixos do mês, próximas datas, prévia da regra, pausar/retomar/encerrar/excluir) e escolha "somente esta"/"esta e as seguintes" ao editar a ocorrência em Lançamentos. bUnit não feito (Syncfusion); integração + validação no contêiner |

## Phase F9 — Budget + Notificações in-app (EPIC-008, EPIC-017 · FIN-044–FIN-047, FIN-079)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-090 | F9 | `BudgetEngine` puro (planejado, realizado por competência, restante, %, limiares) | TODO | T-017 | `Domain/Engines/Budget/*` | Unit | — |
| T-091 | F9 | `Budget`/`BudgetItem` + handlers + copiar mês anterior + migration | TODO | T-090, T-072 | `Domain/Budgets/*`, `Application/Budgets/*` | Integração + isolamento | FIN-044, FIN-045, FIN-047 |
| T-092 | F9 | `Notification` + central in-app | TODO | T-026 | `Domain/Notifications/*`, `Web/Components/Layout/NotificationCenter.razor` | Integração | FIN-079 |
| T-093 | F9 | Alertas 70/80/90/100% (evento único por limiar/categoria/mês) | TODO | T-091, T-092 | `Application/Budgets/Alerts/*` | Integração | FIN-046 |
| T-094 | F9 | UI de orçamento (`SfProgressBar` + rótulo textual) | TODO | T-091 | `Web/Components/Pages/Budgets/*` | bUnit | — |

## Phase F10 — Dashboard (EPIC-027, EPIC-022 · FIN-112, FIN-095)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-095 | F10 | Query agregada do dashboard (saldo, mês, próximas contas, faturas, orçamento) | TODO | T-073, T-084, T-091 | `Application/Dashboard/*` | Integração + teste de desempenho (5.000 transações, p95 < 1,5 s) | — |
| T-096 | F10 | Checklist de primeiro acesso | TODO | T-095 | `Application/Onboarding/Checklist/*`, `Web/Components/Pages/Dashboard/OnboardingChecklist.razor` | Integração | FIN-095 |
| T-097 | F10 | UI do dashboard (wireframe de `03-user-journeys.md`), estados vazios, `SfSkeleton` | TODO | T-095 | `Web/Components/Pages/Dashboard/*` | bUnit + Playwright | FIN-112 |
| T-098 | F10 | **Marco MVP-α**: revisão de DoD, teste exploratório, convite a testadores | TODO | T-097, T-056, T-088, T-094 | — | Suíte completa verde | — |

## Phase F11 — Cash Flow básico (EPIC-012 · FIN-064–FIN-066, FIN-113)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-100 | F11 | `CashFlowEngine` puro: eventos (pendentes, recorrências virtuais, faturas, parcelas de dívidas), saldo diário, `FutureCashDeficit`, trilha de explicação | TODO | T-085, T-080 | `Domain/Engines/CashFlow/*` | Unit com fixtures de `16-cashflow-engine.md` | — |
| T-101 | F11 | Montagem dos inputs (Application) a partir do workspace | TODO | T-100, T-087, T-084 | `Application/CashFlow/*` | Integração | — |
| T-102 | F11 | UI: gráfico de saldo projetado (`SfChart`), alerta de déficit, "Como chegamos nesse resultado?" | TODO | T-101 | `Web/Components/Pages/CashFlow/*` | bUnit | FIN-064–FIN-066 |
| T-103 | F11 | Previsão de fechamento do mês no dashboard + notificação de déficit | TODO | T-101, T-092 | `Application/Dashboard/*` | Integração | FIN-113 |

## Phase F12 — Debts + Avalanche/Snowball (EPIC-010, EPIC-011 · FIN-053–FIN-058)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-105 | F12 | Domain: `Debt`, `DebtPayment` (amortização × juros), atraso derivado, `DebtPaidOff` | TODO | T-071 | `Domain/Debts/*` | Unit | — |
| T-106 | F12 | Application + Infra + migration + UI de dívidas e visão consolidada | TODO | T-105 | `Application/Debts/*`, `Web/Components/Pages/Debts/*` | Integração + isolamento + AuditLog | FIN-053–FIN-056 |
| T-107 | F12 | `DebtEngine` puro: simulação mensal Avalanche e Snowball, mínimos, aporte extra, premissas, `EngineVersion` | TODO | T-017 | `Domain/Engines/Debt/*` | Unit com fixtures DEBT-01/DEBT-02 de `23-testing-strategy.md` | — |
| T-108 | F12 | UI de comparação de estratégias (`SfChart`, tabela acessível) + simulação de aporte extra | TODO | T-106, T-107 | `Web/Components/Pages/Debts/Planner/*` | bUnit | FIN-057, FIN-058 |
| T-109 | F12 | Parcelas de dívidas integradas ao `CashFlowEngine` | TODO | T-106, T-100 | `Application/CashFlow/*` | Integração | — |

## Phase F13 — Onboarding + Diagnóstico v0 (EPIC-022 · FIN-094, FIN-096)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-110 | F13 | Wizard de perfil financeiro (etapas retomáveis, cria registros reais) | TODO | T-062, T-084, T-086, T-106 | `Application/Onboarding/*`, `Web/Components/Pages/Onboarding/*` | Integração + Playwright | FIN-094 |
| T-111 | F13 | Diagnóstico v0 (4 indicadores, faixas, explicação, ações) | TODO | T-101, T-106 | `Domain/Engines/Health/DiagnosticV0/*`, `Application/Onboarding/Diagnostic/*` | Unit com fixture §51 (margem R$ 100) | FIN-096 |

## Phase F14 — Imports OFX/CSV (EPIC-023 · FIN-097–FIN-100)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-115 | F14 | Parsers OFX e CSV (encoding, delimitador, decimal pt-BR) com limites de tamanho | TODO | T-071 | `Infrastructure/Imports/Parsers/*` | Unit com arquivos de exemplo anonimizados | Avaliar biblioteca OFX × parser próprio |
| T-116 | F14 | `ImportBatch` + fluxo upload → preview → confirmação → desfazer | TODO | T-115 | `Domain/Imports/*`, `Application/Imports/*` | Integração | FIN-097, FIN-098 |
| T-117 | F14 | Detecção de duplicados (FITID + heurística) | TODO | T-116 | `Domain/Engines/Imports/DuplicateDetector.cs` | Unit | FIN-099 |
| T-118 | F14 | `TransactionCategorizationEngine` (normalização de comerciante, regras, histórico) + regras a partir de correções | TODO | T-116 | `Domain/Engines/Categorization/*`, `Application/Categorization/*` | Unit + integração | FIN-100 |
| T-119 | F14 | UI de importação (`SfUploader`, `SfGrid` de revisão) | TODO | T-117, T-118 | `Web/Components/Pages/Imports/*` | Playwright | — |

## Phase F15 — Hardening e lançamento MVP-β (EPIC-020, EPIC-021, EPIC-003)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-150 | F15 | Área `/admin`: `PlatformAdmin`/`PlatformSupport`, 2FA obrigatório, usuários/workspaces/assinaturas sem dados financeiros, monitor de webhooks | TODO | T-054, T-037 | `Web/Components/Admin/*`, `Application/Admin/*` | Integração: admin não acessa dados financeiros | FIN-087, FIN-088 |
| T-151 | F15 | Ativar gateway real em staging | BLOCKED | T-057, T-058 | — | Sandbox | D1 |
| T-152 | F15 | Provedor de e-mail real | BLOCKED | T-032 | `Infrastructure/Email/<Provider>/*` | Integração | D8 |
| T-153 | F15 | Feature flags com filtro por workspace | TODO | T-041 | `Infrastructure/FeatureFlags/*` | Integração | FIN-089 |
| T-154 | F15 | Métricas de produto (eventos sem dados financeiros) e de negócio (MRR, churn, falhas) | TODO | T-054 | `Application/Analytics/*` | Unit | FIN-090 |
| T-155 | F15 | LGPD: exportar meus dados (job + link temporário) | TODO | T-027 | `Application/Privacy/ExportMyData/*` | Integração | FIN-092 |
| T-156 | F15 | LGPD: excluir minha conta (carência, anonimização, retenção legal) | TODO | T-155, T-056 | `Application/Privacy/DeleteMyAccount/*` | Integração | FIN-093 · NEEDS LEGAL VALIDATION |
| T-157 | F15 | Encerrar todas as sessões | TODO | T-039 | `Web/Components/Account/Pages/Manage/Sessions.razor` | Integração | FIN-006 |
| T-158 | F15 | Ambientes staging/produção, deploy automatizado, backups e restore testado | BLOCKED | T-029 | `.github/workflows/deploy.yml`, `docs/24-deployment.md` | Restore drill | D7, D3 |
| T-159 | F15 | Revisão de segurança (OWASP ASVS L1), revisão de logs sensíveis, textos jurídicos | TODO | T-150–T-157 | `docs/11-security.md` | Checklist | Gate G1 |
| T-160 | F15 | **Marco MVP-β**: lançamento controlado | TODO | T-159, T-151, T-158 | — | E2E completo | — |

## Phase V1 — Planejamento completo (nível alto; detalhar ao iniciar)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-200 | V1 | Estratégias liberação de fluxo, personalizada, aporte pontual; `DebtPlan` salvo e acompanhamento | TODO | T-107 | `Domain/Engines/Debt/*`, `Application/DebtPlans/*` | Unit + integração | FIN-059–FIN-062 |
| T-201 | V1 | `FinancialHealthEngine` (8 indicadores) + `FinancialSnapshot` mensal (job) | TODO | T-111 | `Domain/Engines/Health/*` | Unit com metodologia de `18-financial-health.md` | FIN-070, FIN-071 |
| T-202 | V1 | Metas e contribuições | TODO | T-071 | `Domain/Goals/*` | Unit + integração | FIN-068, FIN-069 |
| T-203 | V1 | Reserva de emergência, ativos/passivos, patrimônio líquido e evolução | TODO | T-201, T-202 | `Domain/NetWorth/*` | Unit + integração | FIN-109–FIN-111 |
| T-204 | V1 | Plano de Recuperação Financeira + modo recuperação no dashboard | TODO | T-200, T-201, T-203 | `Domain/Engines/Recovery/*` | Unit por etapa | FIN-063, FIN-114 · Gate G2 |
| T-205 | V1 | Projeção 6/12 meses | TODO | T-100 | `Domain/Engines/CashFlow/*` | Unit | FIN-067 |
| T-206 | V1 | "Posso comprar?" e comparação de cenários | TODO | T-205, T-200 | `Domain/Engines/Simulation/*` | Unit | FIN-107, FIN-108 |
| T-207 | V1 | `FinancialInsightEngine` básico (variação por categoria, assinaturas) | TODO | T-118, T-201 | `Domain/Engines/Insights/*` | Unit: nenhum número inventado | FIN-073, FIN-074 |
| T-208 | V1 | Relatórios essenciais e avançados | TODO | T-203 | `Application/Reports/*` | Integração | FIN-076, FIN-077 |
| T-209 | V1 | Preferências de notificação e e-mails de alertas | TODO | T-152 | `Domain/Notifications/*` | Integração | FIN-080, FIN-081 |
| T-210 | V1 | Score consolidado versionado | TODO | T-201 | `Domain/Engines/Health/Score/*` | Unit | FIN-072 |
| T-211 | V1 | Anexos, divisão de transação, orçamento por subcategoria, antecipação de parcelas, Excel, transferência de propriedade | TODO | T-160 | diversos | — | FIN-013, FIN-032, FIN-033, FIN-043, FIN-048, FIN-101 |

## Phase V2 — Conectividade e inteligência (nível alto)

| ID | Phase | Task | Status | Dependencies | Files | Tests | Notes |
|---|---|---|---|---|---|---|---|
| T-300 | V2 | `IBankConnectionProvider` + adaptador de provedor Open Finance, consentimentos, sync assíncrona, revogação | TODO | T-116 | `Application/Abstractions/OpenFinance/*`, `Infrastructure/OpenFinance/*` | Contrato + integração | FIN-082–FIN-084 · Gate G3 · NEEDS VALIDATION |
| T-301 | V2 | `IFinancialAssistant` com ferramentas que chamam queries/engines; validação de que números vêm do engine | TODO | T-201, T-207 | `Application/Assistant/*`, `Infrastructure/AI/*` | Testes de fidelidade numérica | FIN-085, FIN-086 |
| T-302 | V2 | Insights avançados | TODO | T-207 | `Domain/Engines/Insights/*` | Unit | FIN-075 |
| T-303 | V2 | Família avançada (responsáveis, visão por membro, rateio) | TODO | T-160 | `Domain/Workspaces/*` | Integração | Flag `FamilySharing` |
| T-304 | V2 | Exportação CSV/Excel/PDF | TODO | T-208 | `Application/Reports/Export/*` | Integração + autorização | FIN-078 |

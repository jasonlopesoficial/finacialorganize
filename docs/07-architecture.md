# 07 — Arquitetura

> Status: proposta aceita para o MVP · 2026-10-01 · Decisões formais em [`docs/adr/`](adr/) (índice em [`28-adr-index.md`](28-adr-index.md)).
> Este documento detalha o resumo de [`../ARCHITECTURE.md`](../ARCHITECTURE.md) e obedece às regras de [`../CLAUDE.md`](../CLAUDE.md).

## 1. Princípios arquiteturais

1. **Monólito modular** com Clean Architecture pragmática: um único deployable, fronteiras internas claras por módulo (feature), sem microserviços até haver necessidade comprovada.
2. **Domínio e cálculo isolados**: regras financeiras e engines vivem em `Domain`, sem dependência de infraestrutura, e são testáveis sem banco.
3. **Determinismo financeiro**: engines puros, versionados e explicáveis (ADR-008). LLM nunca calcula.
4. **Isolamento de tenant em profundidade**: Workspace como tenant lógico, protegido em quatro camadas (ADR-006).
5. **Backend como fonte da verdade**: assinatura, permissões e saldos são decididos no servidor; a UI apenas reflete.
6. **Integrações atrás de portas**: pagamento, e-mail, Open Finance e IA são interfaces da `Application` implementadas em `Infrastructure` (ADR-007, ADR-010).
7. **Simplicidade primeiro**: sem Redis, sem mensageria externa, sem CQRS com bancos separados no MVP. Cada adição exige justificativa em ADR.

## 2. Visão de contexto (C4 — nível 1)

```mermaid
flowchart LR
    user["Usuário / Membro da família"]
    admin["Administrador do SaaS (PlatformAdmin)"]
    app["FinancialApp<br/>Plataforma SaaS de inteligência financeira"]
    pay["Gateway de pagamento<br/>(Mercado Pago / Stripe)"]
    mail["Provedor de e-mail transacional"]
    of["Provedor Open Finance<br/>(futuro, V2)"]
    ai["Provedor LLM<br/>(futuro, V2)"]
    obs["Observabilidade<br/>(OTLP / error tracking)"]

    user -- "HTTPS (navegador)" --> app
    admin -- "HTTPS + 2FA (/admin)" --> app
    app -- "API + webhooks" --> pay
    pay -- "webhooks assinados" --> app
    app -- "SMTP/API" --> mail
    app -. "consentimento + sync" .-> of
    app -. "resultados estruturados" .-> ai
    app -- "OTLP" --> obs
```

## 3. Contêineres (C4 — nível 2)

```mermaid
flowchart TB
    browser["Navegador<br/>Blazor Interactive Server (SignalR)"]
    subgraph host["Host ASP.NET Core — FinancialApp.Web"]
        ui["Blazor Web App<br/>app do cliente + área /admin"]
        api["Minimal API /api/v1<br/>+ endpoints de webhook"]
        jobs["Hangfire Server<br/>(jobs recorrentes e fila)"]
        outbox["Outbox Dispatcher"]
    end
    db[("PostgreSQL 17<br/>dados + Identity + Hangfire + outbox/inbox")]
    pay["Gateway de pagamento"]
    mail["E-mail transacional"]
    otel["Coletor OpenTelemetry"]

    browser <--> ui
    browser --> api
    ui --> db
    api --> db
    jobs --> db
    outbox --> db
    outbox --> mail
    api <-- "webhooks" --> pay
    jobs --> pay
    host --> otel
```

No MVP, UI, API e jobs rodam **no mesmo processo** (simplicidade operacional). A separação do Hangfire Server em um worker dedicado é uma evolução prevista quando a carga de jobs justificar: basta um segundo host que registre apenas `Infrastructure` + `Application` e o servidor do Hangfire.

## 4. Componentes (C4 — nível 3)

```mermaid
flowchart TB
    subgraph web["FinancialApp.Web"]
        pages["Components/Pages<br/>(Blazor por módulo)"]
        ds["Components/DesignSystem<br/>(wrappers Syncfusion)"]
        endpoints["Endpoints/V1<br/>(Minimal API por módulo)"]
        webhooks["Endpoints/Webhooks"]
        adminui["Areas/Admin"]
        authz["Authorization<br/>(políticas e handlers)"]
        tenantres["TenantResolution<br/>(middleware / circuit handler)"]
    end
    subgraph appl["FinancialApp.Application"]
        handlers["Features/*<br/>Commands, Queries, Handlers, Validators"]
        ports["Abstractions<br/>(IAppDbContext, ITenantContext, IPaymentGateway, IEmailSender, IBankConnectionProvider, IFinancialAssistant)"]
        result["Common/Result"]
    end
    subgraph dom["FinancialApp.Domain"]
        aggs["Aggregates<br/>(Workspace, Account, Transaction, CreditCard, Debt, Budget, Goal...)"]
        vos["Value Objects<br/>(Money, Rate, Period, CompetenceMonth)"]
        engines["Engines<br/>(Debt, CashFlow, Budget, Installment, Recurrence, FinancialHealth, Insight, Categorization)"]
        events["Domain Events"]
    end
    subgraph infra["FinancialApp.Infrastructure"]
        ef["Persistence<br/>(AppDbContext, configurations, interceptors, migrations)"]
        ident["Identity"]
        gw["Payments<br/>(MercadoPagoGateway, FakePaymentGateway)"]
        mailer["Email"]
        jobsimpl["Jobs<br/>(Hangfire)"]
        ob["Outbox / Inbox"]
        ofimpl["OpenFinance (V2)"]
        aiimpl["AI (V2)"]
    end

    pages --> handlers
    endpoints --> handlers
    webhooks --> handlers
    adminui --> handlers
    pages --> ds
    handlers --> ports
    handlers --> aggs
    handlers --> engines
    ef -. "implementa" .-> ports
    gw -. "implementa" .-> ports
    mailer -. "implementa" .-> ports
    ofimpl -. "implementa" .-> ports
    aiimpl -. "implementa" .-> ports
    jobsimpl --> handlers
```

### Regras de dependência

| Projeto | Pode referenciar | Não pode referenciar |
|---|---|---|
| `Domain` | apenas BCL | EF Core, ASP.NET Core, `Application`, `Infrastructure`, `Web` |
| `Application` | `Domain`, FluentValidation, abstrações `Microsoft.Extensions.*` | EF Core relacional/Npgsql, `Infrastructure`, `Web` |
| `Infrastructure` | `Application`, `Domain`, EF Core, Npgsql, Hangfire, SDKs externos | `Web` |
| `Web` | todos (composition root) | — |

Verificação automática em `FinancialApp.ArchitectureTests` (NetArchTest), incluindo: componentes Blazor não referenciam `AppDbContext`; uso de `IgnoreQueryFilters()` apenas em tipos allowlisted; ausência de `DateTime.Now`/`DateTime.UtcNow` fora de `Infrastructure/Time`; ausência de `float`/`double` em propriedades de entidades financeiras.

> Sobre `IAppDbContext` na Application: adotamos a abordagem pragmática de expor `DbSet<T>` via interface (a Application depende apenas de `Microsoft.EntityFrameworkCore` **abstrações de consulta**). Alternativa purista (repositórios por agregado) foi descartada por custo — ver ADR-005. Se o time preferir pureza total, repositórios podem ser introduzidos por agregado sem afetar o domínio.

## 5. Estrutura de diretórios

Organização **por feature (vertical slice)** dentro de cada camada. Cada módulo do produto tem uma pasta com o mesmo nome em todos os projetos.

```
FinancialApp.slnx
Directory.Build.props                 # TargetFramework net10.0, Nullable, TreatWarningsAsErrors, AnalysisLevel
Directory.Packages.props              # Central Package Management
docker-compose.yml
.env.example
src/
  FinancialApp.Domain/
    Common/                           # Entity, AggregateRoot, IWorkspaceOwned, ISoftDeletable, DomainEvent, Guard
    ValueObjects/                     # Money, Rate, CompetenceMonth, DateRange, Percentage
    Workspaces/                       # Workspace, WorkspaceMember, Invitation, WorkspaceRole
    Billing/                          # Subscription, Payment, PaymentEvent, SubscriptionStatus (máquina de estados)
    Accounts/                         # Account, AccountType
    Transactions/                     # Transaction, TransactionType, TransactionStatus, Tag, Attachment, InstallmentPlan
    Categories/
    CreditCards/                      # CreditCard, CreditCardInvoice, InvoicePeriodCalculator
    Recurrence/                       # RecurringTransaction, RecurrenceRule
    Budgets/
    Debts/
    Goals/
    NetWorth/                         # Asset, Liability, FinancialSnapshot
    Insights/
    Notifications/
    OpenFinance/                      # BankConnection, BankConsent (V2)
    Auditing/                         # AuditLog (tipos)
    Engines/
      Common/                         # EngineResult<T>, CalculationTrace, EngineVersion
      Installments/                   # InstallmentEngine
      Recurrence/                     # RecurrenceEngine
      Budget/                         # BudgetEngine
      CashFlow/                       # CashFlowEngine
      Debt/                           # DebtEngine (Avalanche, Snowball, CashFlowRelief, Custom)
      Health/                         # FinancialHealthEngine
      Insights/                       # InsightEngine
      Categorization/                 # CategorizationEngine
  FinancialApp.Application/
    Abstractions/                     # IAppDbContext, ITenantContext, ICurrentUser, IPaymentGateway, IEmailSender,
                                      # IBankConnectionProvider, IFinancialAssistant, IFeatureFlags, IAuditWriter
    Common/
      Results/                        # Result, Result<T>, Error, ErrorType
      Messaging/                      # ICommand, IQuery, ICommandHandler, IQueryHandler
      Behaviors/                      # Decorators: validação, logging, autorização, transação
      Pagination/
    Features/
      Workspaces/
        CreateWorkspace/              # CreateWorkspaceCommand.cs, Handler.cs, Validator.cs
        InviteMember/
        AcceptInvitation/
        ...
      Billing/  Accounts/  Transactions/  Categories/  CreditCards/  Budgets/  Recurrence/
      Debts/  DebtPlanning/  CashFlow/  Goals/  FinancialHealth/  Insights/  Dashboard/
      Onboarding/  Imports/  Notifications/  Reports/  Privacy/  Administration/
    DependencyInjection.cs
  FinancialApp.Infrastructure/
    Persistence/
      AppDbContext.cs
      Configurations/<Módulo>/        # IEntityTypeConfiguration<T>
      Interceptors/                   # TenantSaveChangesInterceptor, AuditableInterceptor, SoftDeleteInterceptor, OutboxInterceptor
      Migrations/
      Seed/                           # categorias padrão
    Identity/                         # ApplicationUser, stores, e-mail sender de Identity
    Tenancy/                          # TenantContext
    Time/                             # relógio do workspace sobre TimeProvider
    Payments/
      MercadoPago/
      Fake/                           # FakePaymentGateway (dev/testes)
    Email/                            # IEmailSender + templates
    Messaging/                        # Outbox, Inbox (webhooks), dispatcher
    Jobs/                             # registros Hangfire e jobs
    FeatureFlags/
    OpenFinance/                      # V2
    AI/                               # V2
    DependencyInjection.cs
  FinancialApp.Web/
    Program.cs
    Components/
      App.razor  Routes.razor
      Layout/                         # MainLayout (SfSidebar), AdminLayout
      DesignSystem/                   # FaMoneyText, FaKpiCard, FaEmptyState, FaGrid<T>, FaDialog, tokens CSS
      Pages/<Módulo>/                 # páginas Blazor por módulo
      Account/                        # páginas Identity (Static SSR)
    Areas/Admin/                      # painel administrativo
    Endpoints/
      V1/<Módulo>Endpoints.cs
      Webhooks/PaymentWebhookEndpoints.cs
    Authorization/                    # políticas, requirements, handlers
    Tenancy/                          # resolução do workspace atual
    Resources/                        # .resx pt-BR (i18n)
    wwwroot/
tests/
  FinancialApp.UnitTests/             # Domain + Engines + Application (com fakes)
  FinancialApp.IntegrationTests/      # Testcontainers PostgreSQL, WebApplicationFactory, tenant isolation
  FinancialApp.ArchitectureTests/     # NetArchTest
  FinancialApp.E2ETests/              # Playwright (a partir da V1)
docs/
```

## 6. Padrões de aplicação

### 6.1 Commands, queries e handlers
- `ICommand<TResult>` / `IQuery<TResult>` são `record`s imutáveis; handlers implementam `ICommandHandler<,>` / `IQueryHandler<,>` (ADR-012).
- Comportamentos transversais por **decorators** registrados na DI (Scrutor ou registro manual — NEEDS VALIDATION da preferência do time): `ValidationDecorator` → `AuthorizationDecorator` → `LoggingDecorator` → `TransactionDecorator` (apenas commands).
- Queries de leitura usam `AsNoTracking()` e projeção direta para DTO.

### 6.2 Result pattern
`Result`/`Result<T>` com `Error(Code, Message, Type)`. Nenhuma exceção para fluxo de negócio. Endpoints convertem para `ProblemDetails`; páginas Blazor exibem via `SfToast` / mensagens de formulário.

### 6.3 Validação
- FluentValidation no servidor é **obrigatória** e roda no decorator antes do handler.
- Validação de UI (DataAnnotations/`SfDataForm`) é complemento de UX.
- Invariantes de domínio (ex.: parcela > 0, fechamento ≠ vencimento) são garantidas também nos construtores/métodos das entidades.

### 6.4 Contexto do tenant e do usuário
- `ICurrentUser` (UserId, claims) e `ITenantContext` (WorkspaceId, Role, TimeZone) são **scoped**.
- Em requisições HTTP: resolvido por middleware a partir da rota da API (`/api/v1/workspaces/{workspaceId}`) ou da preferência de workspace atual; em circuitos Blazor: resolvido no início do circuito e a cada troca de workspace (`CircuitHandler`), sempre **revalidando a associação** `WorkspaceMember` ativa.
- Jobs executam com `ITenantContext` explícito por workspace (o job itera workspaces e abre escopo por workspace).

### 6.5 Tempo
- `TimeProvider` injetado (testes usam `FakeTimeProvider`). `IWorkspaceClock.Today` converte UTC para o fuso do workspace (padrão `America/Sao_Paulo`).
- Engines **não** recebem relógio: recebem `asOf` (data de referência) como parâmetro.

### 6.6 Domain events e Outbox
- Domain events são usados **apenas onde agregam valor**: efeitos colaterais assíncronos ou entre módulos (ex.: `TrialStarted` → e-mail; `PaymentFailed` → dunning; `BudgetLimitReached` → notificação; `DebtPaidOff` → marco de progresso).
- Eventos são persistidos no **Transactional Outbox** (`outbox_messages`) na mesma transação do agregado, via interceptor. Um dispatcher (job Hangfire recorrente) publica para handlers in-process com retry e idempotência.
- Webhooks externos entram por uma **Inbox** (`inbox_messages`) com chave única `(provider, external_event_id)`, garantindo idempotência (ver `13-subscription-billing.md`).

### 6.7 Fluxo de uma transação

```mermaid
sequenceDiagram
    autonumber
    actor U as Usuário
    participant UI as Blazor (TransactionForm)
    participant H as CreateTransactionHandler
    participant V as Validator (FluentValidation)
    participant A as Authorization
    participant T as ITenantContext
    participant D as Domain (Transaction / InstallmentEngine)
    participant EF as AppDbContext + Interceptors
    participant DB as PostgreSQL
    participant OB as Outbox Dispatcher

    U->>UI: Preenche e salva despesa
    UI->>H: CreateTransactionCommand
    H->>V: Validar comando
    V-->>H: Ok ou Result.Validation
    H->>A: Papel permite escrita? (Member+)
    A-->>H: Ok ou Result.Forbidden
    H->>T: WorkspaceId atual
    H->>EF: Carregar conta/cartão/categoria (filtrados por WorkspaceId)
    EF->>DB: SELECT ... WHERE workspace_id = @ws
    H->>D: Criar Transaction (ou plano de parcelas)
    D-->>H: Entidades + DomainEvent TransactionCreated
    H->>EF: SaveChangesAsync
    EF->>EF: TenantInterceptor valida WorkspaceId, Audit e Outbox
    EF->>DB: INSERT transaction(s) + outbox_message (mesma transação)
    DB-->>EF: Commit
    H-->>UI: Result<TransactionDto>
    UI-->>U: SfToast "Despesa registrada"
    OB->>DB: Lê outbox pendente (job)
    OB->>OB: Handlers: orçamento, insights, notificações
```

## 7. Fluxo de autenticação

```mermaid
sequenceDiagram
    autonumber
    actor U as Usuário
    participant P as Páginas Identity (Static SSR)
    participant I as ASP.NET Core Identity
    participant DB as PostgreSQL
    participant M as IEmailSender
    participant RL as Rate Limiter

    Note over U,M: Cadastro e confirmação de e-mail
    U->>P: POST /Account/Register (antiforgery)
    P->>RL: Limite por IP
    P->>I: CreateAsync(user, senha) — política de senha
    I->>DB: INSERT user (EmailConfirmed = false)
    I->>M: Link de confirmação (token de uso único, expira)
    U->>P: GET /Account/ConfirmEmail?userId&code
    P->>I: ConfirmEmailAsync
    I->>DB: EmailConfirmed = true
    P-->>U: Redireciona para onboarding

    Note over U,DB: Login com 2FA
    U->>P: POST /Account/Login
    P->>RL: Limite por IP + usuário
    P->>I: PasswordSignInAsync(lockoutOnFailure: true)
    alt Credenciais inválidas
        I->>DB: AccessFailedCount++ (lockout após N)
        P-->>U: Mensagem genérica
    else 2FA habilitado
        I-->>P: RequiresTwoFactor
        U->>P: POST /Account/LoginWith2fa (TOTP)
        P->>I: TwoFactorAuthenticatorSignInAsync
        I-->>P: Succeeded
    else Sem 2FA
        I-->>P: Succeeded
    end
    P->>DB: AuditLog (login)
    P-->>U: Cookie de autenticação (Secure, HttpOnly, SameSite=Lax)
```

Detalhes de política (senha, lockout, sessões, 2FA obrigatório para `PlatformAdmin`) em `11-security.md`.

## 8. Render mode do Blazor

- **Interactive Server** global para o app autenticado; páginas de Identity em **Static SSR** (necessário para manipular cookies de autenticação). Ver ADR-003.
- Motivos: dados financeiros permanecem no servidor; componentes Syncfusion funcionam plenamente; não há duplicação de contrato UI↔API; um único modelo de autorização.
- Custos: estado por circuito em memória, latência sensível à rede, necessidade de afinidade de sessão ao escalar horizontalmente.

### Escalabilidade de Blazor Server
- **Sticky sessions** obrigatórias no balanceador quando houver mais de uma instância (ou Azure SignalR Service se a cloud for Azure — D7 em aberto).
- Configurar `CircuitOptions` (retenção de circuitos desconectados, `DisconnectedCircuitMaxRetained`, `DisconnectedCircuitRetentionPeriod`) e limites de mensagem do hub SignalR. Valores iniciais a calibrar por teste de carga (NEEDS VALIDATION).
- Evitar manter grandes coleções em estado de componente; usar paginação server-side (`SfGrid` com adaptor customizado chamando queries paginadas).
- Data Protection keys persistidas no PostgreSQL (`PersistKeysToDbContext`) para que cookies/antiforgery sobrevivam a reinícios e múltiplas instâncias.
- Métricas de circuitos ativos expostas (ver `22-observability.md`).

## 9. Estratégia de API

- Minimal APIs agrupadas por módulo em `Endpoints/V1`, prefixo `/api/v1/workspaces/{workspaceId}/...` (ADR-011).
- Versionamento por segmento de URL. OpenAPI gerado pelo pacote nativo `Microsoft.AspNetCore.OpenApi`; UI de documentação habilitada apenas em Development/Staging.
- Os endpoints chamam **os mesmos handlers** usados pela UI Blazor.
- Autenticação no MVP: cookie da própria aplicação (primeira parte) com validação de antiforgery em métodos mutáveis. Tokens para clientes externos/mobile (OpenIddict ou bearer do Identity) ficam para a V2.
- Webhooks de pagamento em `/webhooks/payments/{provider}`: sem cookie, autenticados por **assinatura do provedor** (NEEDS VALIDATION do mecanismo exato por provedor), rate limited, gravação em Inbox e resposta 2xx rápida.
- Paginação por cursor ou `page/pageSize` com limite máximo; filtros server-side. Detalhes em `10-api-design.md`.

## 10. Área administrativa (/admin)

- Área separada (`Areas/Admin`, layout próprio) dentro do mesmo host no MVP; extração para host próprio é possível porque consome apenas handlers de `Features/Administration`.
- Autorização por papéis de plataforma, **independentes** dos papéis de workspace: `PlatformSupport`, `PlatformBilling`, `PlatformAdmin`. 2FA obrigatório.
- Handlers administrativos **não** acessam tabelas financeiras de clientes. Acesso excepcional (ex.: suporte autorizado pelo cliente) exige concessão temporária registrada em `AuditLog` (V1).
- Escopo: usuários, workspaces (metadados), assinaturas, pagamentos, falhas, webhooks (inbox/reprocessamento), feature flags, auditoria, métricas agregadas.

## 11. Feature flags

- `Microsoft.FeatureManagement` para flags globais (configuração) + provedor customizado `IFeatureDefinitionProvider` / filtro que consulta **overrides por workspace** em tabela `feature_flag_overrides` (gerenciada pelo /admin).
- Flags iniciais: `OpenFinance`, `AI`, `DebtPlannerV2`, `FamilySharing`, `InvestmentModule`, `Imports`.
- Abstração `IFeatureFlags.IsEnabledAsync(flag, workspaceId)` na Application para não acoplar handlers ao pacote.
- Flags temporárias têm dono e data de remoção registrados.

## 12. Background jobs

Hangfire com storage PostgreSQL (ADR-009). Agenda em horário de Brasília quando o job é sensível ao dia do usuário; jobs por workspace processam em lotes com `ITenantContext` explícito.

| Job | Tipo | Agenda inicial | Observações |
|---|---|---|---|
| `OutboxDispatcherJob` | recorrente | a cada 15 s (ou loop em `BackgroundService`) | publica domain events; retry exponencial |
| `PaymentWebhookProcessorJob` | fila (enfileirado pelo endpoint) | imediato | processa `inbox_messages`; idempotente |
| `WebhookReprocessJob` | manual (/admin) | sob demanda | reprocessa mensagens com falha |
| `SubscriptionLifecycleJob` | recorrente | diário 03:00 | expiração de trial sem pagamento, transições de dunning, suspensão |
| `TrialReminderJob` | recorrente | diário 09:00 | e-mails D-7, D-3, D-1 |
| `RecurrenceMaterializationJob` | recorrente | diário 01:00 | materializa ocorrências dentro da janela configurada (ver `06-business-rules.md`) |
| `CreditCardInvoiceJob` | recorrente | diário 02:00 | fecha faturas no dia de fechamento e abre a próxima |
| `InstallmentGenerationJob` | fila | ao criar compra parcelada (se volume alto) | normalmente síncrono; job apenas para importações grandes |
| `FinancialSnapshotJob` | recorrente | diário 04:00 (e mensal no dia 1) | snapshots de patrimônio/indicadores para histórico |
| `InsightGenerationJob` | recorrente | diário 05:00 | executa `InsightEngine` por workspace ativo |
| `CashFlowAlertJob` | recorrente | diário 06:00 | detecta `FutureCashDeficit` e gera notificação |
| `BillDueReminderJob` | recorrente | diário 08:00 | contas vencendo, fatura fechando |
| `EmailDispatchJob` | fila | imediato | envio com retry; nunca dentro da transação |
| `BankSyncJob` | recorrente/fila | V2 | sincronização Open Finance |
| `ImportProcessingJob` | fila | sob demanda | parsing de arquivos grandes |
| `DataExportJob` / `AccountDeletionJob` | fila | sob demanda / diário | LGPD: exportação e exclusão após período de carência |
| `RetentionCleanupJob` | recorrente | semanal | expurgo conforme política de retenção |

Regras: todo job é **idempotente** e reexecutável; não loga dados financeiros; registra métricas de duração e falhas; dashboard do Hangfire acessível apenas a `PlatformAdmin`.

## 13. Caching

- **Nenhum cache distribuído no MVP.** PostgreSQL com índices adequados atende o volume inicial.
- `IMemoryCache` pontual e justificado: catálogo de categorias padrão, definições de feature flags, metadados do workspace (TTL curto, chave sempre incluindo `WorkspaceId`).
- Redis apenas com justificativa em ADR (ex.: múltiplas instâncias precisando de cache compartilhado, rate limiting distribuído, backplane).
- Resultados de engines (projeções) são recalculados sob demanda; se o custo crescer, persistir resultado versionado por workspace, invalidado por eventos.

## 14. Internacionalização

- Textos de UI em `.resx` via `IStringLocalizer`; cultura padrão `pt-BR`, `RequestLocalizationMiddleware` configurado.
- Formatação de moeda/data sempre por `CultureInfo` do usuário; armazenamento é neutro (decimal, `date`, UTC).
- Moeda por workspace (`BRL` no MVP); `Money` carrega o código ISO 4217.
- Localização do Syncfusion: carregar recursos pt-BR da biblioteca (NEEDS VALIDATION do pacote/arquivo de localização oficial do Syncfusion Blazor).
- Fuso horário por workspace.

## 15. Segurança na arquitetura (resumo)

HTTPS/HSTS, cookies Secure/HttpOnly, antiforgery, CSP, rate limiting nativo (`Microsoft.AspNetCore.RateLimiting`), lockout, 2FA, políticas de autorização por papel de workspace e por papel de plataforma, secrets fora do repositório, Data Protection persistida. Detalhes em `11-security.md`.

## 16. Evolução prevista

| Gatilho | Evolução |
|---|---|
| Carga de jobs afetando latência da UI | Worker dedicado para Hangfire |
| Múltiplas instâncias sem afinidade possível | Azure SignalR Service ou equivalente; Redis para rate limiting distribuído |
| Cliente mobile/PWA | Autenticação por token na API; endpoints já existentes |
| Auditoria exigindo isolamento no banco | PostgreSQL RLS como defesa adicional (ADR-006) |
| Relatórios pesados | Read models materializados / réplica de leitura |

## Fontes
- Render modes do Blazor: https://learn.microsoft.com/aspnet/core/blazor/components/render-modes
- OpenAPI nativo no ASP.NET Core: https://learn.microsoft.com/aspnet/core/fundamentals/openapi/overview
- Hangfire.PostgreSql (NuGet, alvo .NET Standard 2.0): https://www.nuget.org/packages/Hangfire.PostgreSql/
- Microsoft.FeatureManagement: https://learn.microsoft.com/azure/azure-app-configuration/feature-management-dotnet-reference

## Atualização — execução serializada por escopo (2026-10-02)

Em Blazor Server, componentes de uma mesma página inicializam em paralelo e compartilham o `DbContext` do circuito (escopo), que não aceita operações simultâneas (erro "A second operation was started on this context instance"). Decisão: todo caso de uso passa pelo decorador `SerializedCommand/QueryHandlerDecorator`, que serializa a execução **dentro do escopo** (`ScopedExecutionGate`, com reentrância para chamadas aninhadas). Circuitos/requisições diferentes seguem em paralelo. Alternativa descartada por ora: `IDbContextFactory` com contexto por operação (exigiria refatorar todos os handlers e o Identity). Código da Web fora de handlers não deve consultar o banco de forma concorrente.

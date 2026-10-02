# CLAUDE.md — Memória do Projeto

> Leia este arquivo inteiro antes de qualquer tarefa. Ele é a fonte de verdade das decisões vigentes.
> Em caso de conflito: ADR aceito > este arquivo > demais documentos em `/docs`.
> Acompanhamento de execução: [`docs/IMPLEMENTATION-PLAN.md`](docs/IMPLEMENTATION-PLAN.md).

## 1. Produto

Plataforma SaaS de **gestão e inteligência financeira pessoal e familiar** para o Brasil (pt-BR, BRL), posicionada como **"GPS Financeiro"**: um *Financial Decision Support System*, não apenas um *tracker*.

Fluxo conceitual: `DATA → UNDERSTANDING → FORECAST → PLAN → ACTION → MONITORING → ADJUSTMENT`.

Jornada do cliente: `Desorganizado → Organizado → Fluxo positivo → Sem dívidas → Reserva construída → Metas → Patrimônio → Independência financeira`.

Toda funcionalidade deve responder pelo menos uma pergunta:
1. Onde meu dinheiro está?
2. Para onde meu dinheiro está indo?
3. O que acontecerá com meu dinheiro?
4. Como posso melhorar minha situação?
5. Estou avançando?

Diferenciais: motor de dívidas e estratégias de quitação, plano de recuperação financeira, fluxo de caixa projetado, simulador "Posso comprar?", saúde financeira explicável, finanças familiares.

Modelo comercial: assinatura de R$ 19,90/mês, trial de 30 dias **com meio de pagamento obrigatório** (tokenizado no gateway).

Nome comercial: **a definir**. Codinome técnico: `FinancialApp`.

## 2. Stack

| Camada | Tecnologia |
|---|---|
| Runtime | .NET 10 (SDK 10.0.x), C# 14 |
| Web/UI | ASP.NET Core + Blazor Web App, render mode **Interactive Server** (páginas de Identity em Static SSR) |
| Componentes UI | Syncfusion Blazor (biblioteca principal) + Design System próprio (`FinancialApp.Web/Components/DesignSystem`) |
| Banco | PostgreSQL 17 + EF Core 10 + Npgsql |
| Identidade | ASP.NET Core Identity (cookies, e-mail confirmado, 2FA TOTP, lockout) |
| Jobs | Hangfire + storage PostgreSQL (ver ADR-009) + Transactional Outbox |
| API | Minimal APIs versionadas `/api/v1`, OpenAPI nativo (`Microsoft.AspNetCore.OpenApi`) |
| Validação | FluentValidation (server-side obrigatório) |
| Observabilidade | `ILogger` estruturado + OpenTelemetry (logs, traces, métricas), Health Checks |
| Testes | xUnit v3, Shouldly, NSubstitute, Testcontainers (PostgreSQL), bUnit, Playwright, NetArchTest |
| Local | Docker Compose: `app` + `postgres` (Redis **não** entra até haver justificativa) |

Bibliotecas **proibidas** sem novo ADR: MediatR e AutoMapper (licenciamento comercial desde 2025), FluentAssertions v8+ (licença), qualquer biblioteca de UI concorrente do Syncfusion, ORMs adicionais.

## 3. Arquitetura (Clean Architecture pragmática, monólito modular)

```
src/
  FinancialApp.Domain/          Entidades, Value Objects, eventos de domínio, Engines de cálculo (puros)
  FinancialApp.Application/     Casos de uso (commands/queries + handlers), validadores, portas (interfaces), DTOs, Result
  FinancialApp.Infrastructure/  EF Core/PostgreSQL, Identity stores, gateways (pagamento, e-mail, open finance, IA), jobs, outbox
  FinancialApp.Web/             Blazor (app do cliente + área /admin), Minimal API /api/v1, composition root
tests/
  FinancialApp.UnitTests/
  FinancialApp.IntegrationTests/
  FinancialApp.ArchitectureTests/
docs/                           Documentação de produto e técnica (pt-BR)
docs/adr/                       Architecture Decision Records
```

Regras de dependência (verificadas por `ArchitectureTests`):
- `Domain` não referencia nenhum outro projeto nem pacotes de infraestrutura (sem EF Core, sem ASP.NET).
- `Application` referencia apenas o projeto `Domain`; pacotes permitidos: `Microsoft.EntityFrameworkCore` (base, para `IAppDbContext`/LINQ), FluentValidation e abstrações `Microsoft.Extensions.*` (ver ADR-005). Nada de Npgsql, ASP.NET Core ou SDKs de provedores.
- `Infrastructure` referencia `Application` e `Domain`.
- `Web` é o composition root; componentes Blazor e endpoints chamam **handlers da Application**, nunca o `DbContext` diretamente.
- Blazor (Interactive Server) consome a Application **in-process**; a API REST expõe os mesmos handlers para clientes futuros (mobile/PWA/integrações).

Casos de uso: interfaces próprias `ICommandHandler<TCommand, TResult>` / `IQueryHandler<TQuery, TResult>`, registradas por DI. Sem mediator.

### Result Pattern
`Result`, `Result<T>` e `Error` ficam em `FinancialApp.Domain.Common` (shared kernel), para que o domínio também retorne falhas sem exceptions. Todo handler retorna `Result` / `Result<T>` com `Error { Code, Message, Type }`, onde `Type ∈ { Validation, NotFound, Conflict, Forbidden, Unauthorized, Failure }`. Exceptions apenas para falhas inesperadas. Mapeamento para HTTP: Validation→400 (ProblemDetails), NotFound→404, Conflict→409, Forbidden→403, Unauthorized→401, Failure→500.

## 4. Multitenancy (Workspace = tenant lógico)

- `User` **nunca** possui dados financeiros diretamente. Dados financeiros pertencem ao `Workspace`.
- Um `User` pode participar de vários `Workspace` via `WorkspaceMember` (papéis: `Owner`, `Admin`, `Member`, `Viewer`).
- Tipo do workspace: `Individual` ou `Family`.
- Toda entidade financeira implementa `IWorkspaceOwned { Guid WorkspaceId }`.
- Proteções obrigatórias:
  1. `ITenantContext` (scoped) resolve o workspace atual e **revalida a associação** do usuário;
  2. EF Core **global query filter** por `WorkspaceId` em toda entidade `IWorkspaceOwned`;
  3. `SaveChangesInterceptor` que preenche e **rejeita** gravação com `WorkspaceId` divergente;
  4. Chaves estrangeiras compostas `(workspace_id, id)` entre entidades financeiras, impedindo referência cruzada no banco;
  5. `IgnoreQueryFilters()` proibido fora de código allowlisted (teste de arquitetura);
  6. Testes de integração de **tenant isolation** para todo endpoint/handler novo.
- Row Level Security do PostgreSQL: avaliado como defesa adicional (ADR-006), não obrigatório no MVP.
- API: `/api/v1/workspaces/{workspaceId}/...`. UI: workspace atual em preferência do usuário, revalidado a cada circuito/requisição.

## 5. Regras financeiras (invioláveis)

- Dinheiro: `decimal` em C#, `numeric(19,4)` no PostgreSQL. **Nunca** `float`/`double`.
- Taxas: `numeric(12,8)` como fração (0,0299 = 2,99% a.m.). Sempre registrar a periodicidade (mensal/anual).
- Value Object `Money(decimal Amount, string Currency)`; operações entre moedas diferentes são proibidas.
- Arredondamento: cálculo em precisão total; arredondar para 2 casas (BRL) só ao materializar valores (parcelas, faturas, exibição) com `MidpointRounding.AwayFromZero`. Diferença de centavos de parcelamento vai para a **primeira** parcela.
- Valores armazenados **positivos**; o sinal vem do tipo da transação.
- Datas financeiras: `DateOnly` (`date` no banco). Instantes: `DateTimeOffset` em UTC (`timestamptz`). "Hoje" é calculado no fuso do workspace (padrão `America/Sao_Paulo`) via `TimeProvider`. Nunca usar `DateTime.Now`.
- Competência (`CompetenceDate`) é distinta da data de pagamento/vencimento. Relatórios de gastos usam competência; fluxo de caixa usa data de caixa.
- Compra no cartão é despesa na competência da compra; pagamento de fatura é **movimentação entre contas** (não é despesa de novo — evitar dupla contagem).
- Transferência entre contas não é receita nem despesa.
- `Overdue` é **derivado** (Pending + vencimento < hoje), não persistido.
- Engines de cálculo (`DebtEngine`, `CashFlowEngine`, `BudgetEngine`, `InstallmentEngine`, `RecurrenceEngine`, `FinancialHealthEngine`, `InsightEngine`, `CategorizationEngine`) são **funções puras e determinísticas**: recebem inputs imutáveis, não acessam banco nem relógio do sistema, retornam resultado + **trilha de explicação** + `EngineVersion`.
- **LLM nunca calcula** valores financeiros. A IA apenas explica resultados estruturados produzidos pelos engines.
- Insights e recomendações só usam dados reais do workspace. Nunca inventar números. Nunca apresentar projeção como promessa ou garantia.

## 6. Segurança e privacidade

- Nunca armazenar número completo de cartão nem CVV. Cartão é tokenizado **no front-end pelo SDK do gateway**; o servidor recebe só o token. Persistir apenas: provider, customer id, subscription id, payment method token/id, brand, last4, mês/ano de expiração.
- Estado da assinatura é definido pelo backend via **webhooks idempotentes** (tabela de inbox com chave única por evento do provedor). O front-end nunca decide o estado.
- Nunca logar: senhas, tokens, CVV, PAN, segredos, conteúdo financeiro detalhado desnecessário.
- Secrets: variáveis de ambiente / user-secrets (dev) / secret manager (prod). Nada de secrets no repositório. `.env` é ignorado; `.env.example` é versionado.
- Administradores do SaaS (`PlatformAdmin`) **não** têm acesso a dados financeiros dos clientes por padrão (least privilege; acesso excepcional exige justificativa e fica auditado).
- Operações críticas geram `AuditLog` (login, e-mail, senha, 2FA, convites, membros, assinatura, dívidas, importações, integrações, exclusões).
- LGPD: privacy by design; `ExportMyData`, `DeleteMyAccount`, `RevokeConsent`. Pontos jurídicos marcados **NEEDS LEGAL VALIDATION**.

## 7. Não inventar

Não inventar APIs, recursos do Syncfusion, endpoints do Mercado Pago/Stripe, requisitos do Open Finance Brasil ou regras da LGPD. Consultar documentação oficial (Context7 / site oficial), citar a fonte no documento e marcar o que não foi validado com **`NEEDS VALIDATION`**.

## 8. Convenções

- Código, identificadores, nomes de tabela/coluna: **inglês**. Tabelas/colunas em `snake_case` (convenção Npgsql), classes em PascalCase.
- UI e documentação: **pt-BR** com acentuação correta. Textos de UI via `IStringLocalizer` (resources), preparando i18n.
- IDs: `Guid` versão 7 (`Guid.CreateVersion7()`), gerados na aplicação.
- Concorrência otimista via `xmin` (PostgreSQL) nas entidades editáveis.
- Identity: schema **v3** (com passkeys) definido só em `IdentitySchema` (Infrastructure). O `IdentityDbContext` lê a versão de `IdentityOptions` no provedor de serviços; contextos criados fora da DI (design-time, testes) usam `UseIdentitySchemaOptions()`. O teste `Runtime_model_matches_migrations` protege contra divergência.
- Convenções transversais do EF (`CrossCuttingConventions`) só tocam entidades do domínio; nunca chamar `modelBuilder.Entity(...)` em tipos de terceiros.
- Soft delete (`IsDeleted`, `DeletedAt`) em entidades financeiras editáveis pelo usuário; entidades de catálogo usam `Archived`; logs/eventos de pagamento são imutáveis. Detalhes em `docs/09-database-design.md`.
- Identificadores de documentação: requisitos `FR-###`/`NFR-###`, regras `BR-<ÁREA>-###`, histórias `FIN-###`, épicos `EPIC-###`, riscos `RSK-###`, ADRs `ADR-###`.
- Git: Conventional Commits (`feat:`, `fix:`, `docs:`, `refactor:`, `test:`, `chore:`), commits pequenos e coesos. Não commitar sem pedido do usuário.
- Diagramas: Mermaid (alvo: versão 11.6+). Em `sequenceDiagram`, **nunca usar `;` no texto de mensagens/notas** (é separador de instrução e quebra o parse); use vírgula ou "e". Validar todo diagrama novo renderizando-o antes de concluir.

## 9. Comandos

```bash
docker compose up -d postgres                       # banco local
dotnet build                                        # build da solução
dotnet test                                         # todos os testes (Integration exige Docker)
dotnet test --project tests/FinancialApp.UnitTests  # só unitários (Microsoft Testing Platform, ver global.json)
set -a && . ./.env && set +a                        # exporta variáveis (dotnet run não lê .env)
dotnet run --project src/FinancialApp.Web --no-launch-profile --urls http://localhost:5101   # migra sozinho em Development
dotnet tool restore                                 # instala dotnet-ef (manifesto dotnet-tools.json)
dotnet ef migrations add <Nome> -p src/FinancialApp.Infrastructure -s src/FinancialApp.Infrastructure -o Persistence/Migrations
# aplicar: exporte ConnectionStrings__Default (Host=localhost) e rode
dotnet ef database update -p src/FinancialApp.Infrastructure -s src/FinancialApp.Infrastructure
```
Migrations usam o `DesignTimeDbContextFactory` da Infrastructure (não exigem a Web). A pasta `Persistence/Migrations` é código gerado (fora dos analisadores).

## 10. Testes obrigatórios

- Engines: testes unitários com fixtures financeiras realistas e valores esperados calculados manualmente/documentados.
- Todo handler que lê/grava dados financeiros: teste de **tenant isolation** e de **autorização por papel**.
- Ciclo de assinatura: testes de máquina de estados e de idempotência de webhook.
- Testes de arquitetura para regras de dependência e proibições (`IgnoreQueryFilters`, `DateTime.Now`, `float/double` em dinheiro).

## 11. Definition of Done

Uma funcionalidade só está concluída com: Domain; Application; Infrastructure; UI; validação server-side; autorização; testes (unit + integração + isolamento); logging; documentação atualizada (docs + `IMPLEMENTATION-PLAN.md`); migration quando necessária. Trabalhar **verticalmente**, um módulo por vez.

## 12. Mapa da documentação

`docs/00..30-*.md` (produto, arquitetura, domínio, banco, API, segurança, LGPD, billing, engines, roadmap, backlog, riscos, benchmark), `docs/adr/`, `docs/IMPLEMENTATION-PLAN.md`, `ARCHITECTURE.md`, `SECURITY.md`, `CONTRIBUTING.md`.

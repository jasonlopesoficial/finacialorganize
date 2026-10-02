# FinancialApp — GPS Financeiro

> Codinome técnico. Nome comercial a definir.

Plataforma SaaS de **gestão e inteligência financeira pessoal e familiar** para o Brasil. Não é apenas um controle de receitas e despesas: é um **sistema de apoio à decisão financeira** que ajuda a pessoa ou a família a entender onde está, projetar o que vai acontecer e seguir um plano para melhorar — sair das dívidas, construir reserva, alcançar metas e formar patrimônio.

```
Passado → entender o que aconteceu
Presente → mostrar a situação atual
Futuro → projetar o que acontecerá
Ação → recomendar um plano
```

## Status
**Fase de documentação e planejamento.** Nenhum código de aplicação ainda. Acompanhe o progresso em [`docs/IMPLEMENTATION-PLAN.md`](docs/IMPLEMENTATION-PLAN.md).

## Stack
| Camada | Tecnologia |
|---|---|
| Runtime | .NET 10, C# 14 |
| UI | Blazor Web App (Interactive Server) + Syncfusion Blazor |
| Banco | PostgreSQL 17, EF Core 10 (Npgsql) |
| Identidade | ASP.NET Core Identity (2FA, e-mail confirmado) |
| Jobs | Hangfire + PostgreSQL |
| Observabilidade | OpenTelemetry, Health Checks |
| Testes | xUnit v3, Shouldly, NSubstitute, Testcontainers, bUnit, Playwright, NetArchTest |
| Ambiente local | Docker Compose (`app` + `postgres`) |

## Pré-requisitos
- .NET SDK 10.0.x (`dotnet --list-sdks`)
- Docker Desktop (ou engine compatível) com Docker Compose
- Chave de licença Syncfusion (ver [ADR-004](docs/adr/ADR-004-syncfusion.md))

## Como rodar localmente

Pré-requisitos: .NET SDK 10.0.300+ e Docker.

```bash
cp .env.example .env                     # ajuste as variáveis locais (nunca versione o .env)
docker compose up -d postgres            # sobe apenas o banco
dotnet tool restore                      # dotnet-ef
set -a && . ./.env && set +a             # exporta as variáveis (o dotnet run não lê o .env)
dotnet run --project src/FinancialApp.Web --no-launch-profile --urls http://localhost:5101
```

Em `Development` a aplicação aplica as migrations ao subir (`Database:MigrateOnStartup`). Em Staging/Production
as migrations são um passo separado do deploy.

Ou tudo em containers (app em http://localhost:8080):

```bash
docker compose up --build
```

Caixa de e-mails de desenvolvimento (Mailpit): http://localhost:8025 — sobe com `docker compose up -d mailpit`.

Endereços úteis em Development: `/health/live`, `/health/ready`, `/openapi/v1.json`, `/jobs` (painel do Hangfire, só local).

Testes (Microsoft Testing Platform; integração usa Testcontainers e exige Docker):

```bash
dotnet test                                          # todos
dotnet test --project tests/FinancialApp.UnitTests   # apenas unitários
```

Migrations:

```bash
dotnet ef migrations add <Nome> -p src/FinancialApp.Infrastructure -s src/FinancialApp.Infrastructure -o Persistence/Migrations
dotnet ef database update -p src/FinancialApp.Infrastructure -s src/FinancialApp.Infrastructure   # usa ConnectionStrings__Default
```

## Estrutura
```
src/
  FinancialApp.Domain/          entidades, value objects, engines de cálculo (puros)
  FinancialApp.Application/     casos de uso, validação, portas, Result
  FinancialApp.Infrastructure/  EF Core, Identity, gateways, jobs, outbox
  FinancialApp.Web/             Blazor (cliente + /admin), API /api/v1, webhooks
tests/
  FinancialApp.UnitTests/  FinancialApp.IntegrationTests/  FinancialApp.ArchitectureTests/
docs/                           documentação de produto e técnica
docs/adr/                       decisões de arquitetura
```

## Documentação
| Documento | Conteúdo |
|---|---|
| [`CLAUDE.md`](CLAUDE.md) | Memória do projeto: regras, convenções, Definition of Done |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Resumo da arquitetura |
| [`docs/ANALYSIS.md`](docs/ANALYSIS.md) | Lacunas, contradições e decisões pendentes |
| [`docs/07-architecture.md`](docs/07-architecture.md) | Arquitetura detalhada e diagramas |
| [`docs/28-adr-index.md`](docs/28-adr-index.md) | Índice de ADRs |
| [`docs/IMPLEMENTATION-PLAN.md`](docs/IMPLEMENTATION-PLAN.md) | Plano e status de implementação |
| [`docs/`](docs/) | Visão, requisitos, domínio, banco, API, segurança, LGPD, engines, roadmap, backlog, riscos |
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | Como contribuir |
| [`SECURITY.md`](SECURITY.md) | Política de segurança |

## Princípios
1. Workspace é o tenant: nenhum dado cruza workspaces.
2. Cálculos financeiros são determinísticos, testados e explicáveis; IA apenas explica.
3. Dinheiro é `decimal`/`numeric(19,4)`; nunca `float`.
4. Nunca armazenar dados completos de cartão; nunca versionar secrets.
5. Toda funcionalidade responde: onde está meu dinheiro, para onde vai, o que acontecerá, como melhorar, estou avançando?

## Licença
Proprietário — todos os direitos reservados (a confirmar).

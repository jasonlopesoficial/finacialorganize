# ADR-005 — Clean Architecture pragmática em monólito modular

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
O domínio é rico (dívidas, cartões, parcelas, projeções) e precisa ser testável isoladamente. A equipe é pequena; microserviços trariam custo operacional sem benefício no estágio atual. O prompt de produto sugere quatro projetos (Domain, Application, Infrastructure, Web) e pede para evitar overengineering.

## Decision
- Quatro projetos de produção: `Domain`, `Application`, `Infrastructure`, `Web`; três de teste (Unit, Integration, Architecture) e E2E a partir da V1.
- Organização **por feature (vertical slice)** dentro de cada projeto.
- **Pragmatismo na persistência:** a Application acessa dados por `IAppDbContext` (expõe `DbSet<T>` e `SaveChangesAsync`), dependendo apenas do pacote base `Microsoft.EntityFrameworkCore` — nunca de `Npgsql`/relacional. Não há repositórios genéricos.
- Engines de cálculo ficam no `Domain` (puros, sem dependências) — ADR-008.
- Regras de dependência verificadas por testes de arquitetura.

> Observação: o `CLAUDE.md` diz "Application referencia apenas Domain". Esta ADR refina a regra: além do `Domain`, a Application pode referenciar pacotes de **abstração** (`Microsoft.EntityFrameworkCore` base, `FluentValidation`, `Microsoft.Extensions.*.Abstractions`). Atualizar o `CLAUDE.md` ao aceitar esta ADR.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Clean pragmática com `IAppDbContext` (escolhida) | Menos código; LINQ com projeções eficientes; testável com Testcontainers | Application conhece EF Core (abstração); testes unitários de handlers exigem banco ou fakes de `DbSet` |
| Clean "pura" com repositórios por agregado | Application totalmente desacoplada de EF | Muito boilerplate; consultas de leitura ficam engessadas |
| Monólito em camadas tradicionais (sem Application) | Simples | Lógica tende a migrar para UI/controllers |
| Microserviços | Escala independente | Custo operacional e de consistência injustificado |

## Consequences
- Handlers são testados principalmente por **testes de integração** com PostgreSQL real; engines e domínio por testes unitários.
- A extração de módulos para serviços futuros é viável porque as features já estão isoladas por pasta e eventos de outbox.

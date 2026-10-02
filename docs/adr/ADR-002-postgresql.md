# ADR-002 — PostgreSQL como banco principal

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
Dados financeiros exigem consistência transacional (ACID), tipos decimais exatos, integridade referencial forte e consultas analíticas (agregações por período/categoria). Também queremos usar o mesmo banco para Identity, Hangfire, outbox/inbox e Data Protection, reduzindo a quantidade de serviços.

## Decision
Usar **PostgreSQL 17** com **EF Core 10 + Npgsql**. Convenções: `snake_case`, dinheiro em `numeric(19,4)`, taxas em `numeric(12,8)`, datas financeiras em `date`, instantes em `timestamptz` (UTC), concorrência otimista por `xmin`, `CHECK constraints` para invariantes simples, índices compostos iniciando por `workspace_id`.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| PostgreSQL (escolhida) | Open source, `numeric` exato, RLS disponível, JSONB, ótimo suporte Npgsql, disponível em todas as clouds | Operação de backups/HA necessária |
| SQL Server | Integração forte com .NET | Licenciamento e custo de hospedagem |
| MySQL | Popular, barato | RLS ausente, CHECK constraints historicamente fracas, menos recursos analíticos |
| NoSQL (MongoDB/Cosmos) | Esquema flexível | Inadequado para integridade financeira e relatórios relacionais |

## Consequences
- Hangfire exige pacote comunitário `Hangfire.PostgreSql` (ver ADR-009).
- RLS fica disponível como defesa adicional futura (ADR-006).
- Backups e PITR são obrigatórios em produção (ver `24-deployment.md`).
- Testes de integração usam PostgreSQL real via Testcontainers (sem provider InMemory).

# ADR-006 — Multitenancy lógica por Workspace

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
Dados financeiros pertencem a um `Workspace` (Individual ou Familiar), não ao `User`. Um usuário pode participar de vários workspaces. Vazamento entre tenants é o risco de segurança mais grave do produto.

## Decision
Banco compartilhado, esquema compartilhado, coluna `workspace_id` em toda entidade financeira (`IWorkspaceOwned`), com **defesa em profundidade**:
1. `ITenantContext` scoped resolve o workspace e **revalida a associação ativa** do usuário a cada requisição/circuito.
2. **Global query filter** do EF Core em toda entidade `IWorkspaceOwned` (`e.WorkspaceId == tenant.WorkspaceId`), combinado com filtro de soft delete.
3. **`TenantSaveChangesInterceptor`**: preenche `WorkspaceId` em inserções e rejeita qualquer entidade adicionada/modificada com `WorkspaceId` diferente do contexto.
4. **Chaves estrangeiras compostas** `(workspace_id, id)` entre entidades financeiras (ex.: `transactions(workspace_id, account_id) → accounts(workspace_id, id)`), com `UNIQUE (workspace_id, id)` nas tabelas referenciadas — o banco impede referência cruzada mesmo se o código falhar.
5. `IgnoreQueryFilters()` proibido fora de tipos allowlisted (jobs de plataforma, /admin metadados), verificado por teste de arquitetura.
6. Testes de integração de **tenant isolation** obrigatórios para todo handler/endpoint que lê ou grava dados financeiros.

API explícita: `/api/v1/workspaces/{workspaceId}/...`.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Coluna `workspace_id` + defesas em camadas (escolhida) | Barato, simples de operar, escala para milhares de tenants | Depende de disciplina; erro de código pode vazar (mitigado por FKs compostas e testes) |
| PostgreSQL RLS desde o MVP | Isolamento garantido no banco | Exige `set_config` por transação com pooling de conexões, complica migrations, jobs e /admin |
| Schema por tenant | Isolamento forte | Migrations em milhares de schemas; inviável para workspaces pequenos |
| Banco por tenant | Isolamento máximo | Custo e operação proibitivos para R$ 19,90 |

## Consequences
- **RLS** permanece como opção futura (V1/V2) para defesa adicional: políticas `USING (workspace_id = current_setting('app.workspace_id')::uuid)` com o valor definido por interceptor de conexão/transação. Requer validação de desempenho e de compatibilidade com pooling (NEEDS VALIDATION).
- Jobs que atravessam workspaces iteram explicitamente e abrem um escopo de tenant por workspace.
- Índices compostos começam por `workspace_id`.

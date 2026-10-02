# Como contribuir

Leia antes: [`CLAUDE.md`](CLAUDE.md) (regras vigentes), [`ARCHITECTURE.md`](ARCHITECTURE.md) e o item correspondente em [`docs/IMPLEMENTATION-PLAN.md`](docs/IMPLEMENTATION-PLAN.md).

## 1. Fluxo de trabalho
1. Escolha uma tarefa `TODO` do `IMPLEMENTATION-PLAN.md` cujas dependências estejam `DONE`; marque como `IN PROGRESS`.
2. Crie uma branch a partir da `main`.
3. Implemente **verticalmente** (Domain → Application → Infrastructure → UI/API → testes → docs).
4. Abra um Pull Request pequeno e focado; preencha o checklist abaixo.
5. Após o merge, marque a tarefa como `DONE` (com notas relevantes).

### Branches
| Prefixo | Uso | Exemplo |
|---|---|---|
| `feat/` | funcionalidade | `feat/accounts-crud` |
| `fix/` | correção | `fix/invoice-closing-day` |
| `docs/` | documentação | `docs/debt-engine-examples` |
| `refactor/` | refatoração sem mudança de comportamento | `refactor/tenant-interceptor` |
| `test/` | testes | `test/cashflow-fixtures` |
| `chore/` | build, CI, dependências | `chore/update-npgsql` |

A `main` é protegida: merge apenas via PR com CI verde. Preferir **squash merge** com mensagem no padrão abaixo.

## 2. Conventional Commits
```
<tipo>(<escopo opcional>): <descrição no imperativo, minúscula, sem ponto final>

[corpo opcional: o porquê da mudança]

[rodapé opcional: BREAKING CHANGE: ..., Refs: FIN-012]
```
Tipos: `feat`, `fix`, `docs`, `refactor`, `test`, `chore`, `perf`, `build`, `ci`.
Escopos sugeridos: módulos (`accounts`, `transactions`, `cards`, `budget`, `debts`, `cashflow`, `billing`, `workspace`, `auth`, `admin`, `infra`, `ui`).

Exemplos:
```
feat(transactions): gera parcelas futuras para compras no cartão
fix(billing): ignora webhook duplicado pelo id externo do evento
test(debts): adiciona fixtures de avalanche e snowball
docs(adr): registra decisão de jobs com hangfire
```
Commits pequenos e coesos; nada de "commits gigantes" misturando módulos.

## 3. Checklist de Pull Request (Definition of Done)
- [ ] Domain: entidades/VOs/invariantes implementados e testados
- [ ] Application: handler retorna `Result`; validação FluentValidation server-side
- [ ] Autorização: papel mínimo verificado no handler (e no endpoint)
- [ ] Multitenancy: entidade implementa `IWorkspaceOwned`; FK composta quando referencia outra entidade financeira; **teste de tenant isolation**
- [ ] Infrastructure: configuração EF, índices, constraints; migration revisada (expand/contract)
- [ ] UI: componentes do Design System, estados vazio/carregando/erro, acessibilidade (teclado, rótulos, contraste, não depender só de cor)
- [ ] API: endpoint `/api/v1/workspaces/{workspaceId}/...` com `ProblemDetails` (quando aplicável)
- [ ] Testes: unitários (engines/domínio) + integração (handler/endpoint) passando
- [ ] Logging: eventos relevantes logados **sem** dados sensíveis (ver `docs/22-observability.md` §8)
- [ ] Auditoria: operação crítica gera `AuditLog`
- [ ] Documentação: docs do módulo e `IMPLEMENTATION-PLAN.md` atualizados; ADR quando houver decisão arquitetural
- [ ] Nenhum secret, `.env` ou dado real de cliente no diff
- [ ] Dinheiro em `decimal`; datas com `DateOnly`/`DateTimeOffset` UTC; nenhum `DateTime.Now`

## 4. Padrões de código
- C# moderno: `Nullable` habilitado, file-scoped namespaces, `record` para commands/queries/DTOs, `sealed` por padrão em classes concretas.
- Nomes em inglês; textos de UI em pt-BR via `IStringLocalizer`.
- Async ponta a ponta com `CancellationToken`; nunca `.Result`/`.Wait()`.
- Sem exceptions para fluxo de negócio — use `Result`.
- Sem MediatR, AutoMapper, FluentAssertions v8+ ou bibliotecas de UI concorrentes (ver `CLAUDE.md`).
- Engines: funções puras, sem I/O, recebendo `asOf`; retornam trilha de cálculo e versão.
- Queries de leitura com `AsNoTracking()` e projeção para DTO; paginação server-side.
- `IgnoreQueryFilters()` somente em código allowlisted.
- Formatação garantida por `.editorconfig` + `dotnet format`.

## 5. Testes
| Tipo | Projeto | Quando |
|---|---|---|
| Unitário | `FinancialApp.UnitTests` | domínio, engines, regras puras |
| Integração | `FinancialApp.IntegrationTests` | handlers, endpoints, EF, tenant isolation, autorização, webhooks |
| Arquitetura | `FinancialApp.ArchitectureTests` | regras de dependência e proibições |
| Componentes | bUnit (dentro de UnitTests ou projeto próprio) | componentes do Design System |
| E2E | `FinancialApp.E2ETests` (V1+) | jornadas críticas |

Padrão de nome: `Metodo_Cenario_ResultadoEsperado`. Fixtures financeiras com valores esperados calculados e explicados no próprio teste. Detalhes em `docs/23-testing-strategy.md`.

## 6. Segurança
Vulnerabilidades: siga [`SECURITY.md`](SECURITY.md) — nunca abra issue pública.

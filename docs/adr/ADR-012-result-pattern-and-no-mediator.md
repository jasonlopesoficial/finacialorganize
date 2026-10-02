# ADR-012 — Result pattern e handlers próprios (sem mediator)

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
O produto pede um padrão consistente para sucesso e erros de negócio sem uso de exceptions no fluxo normal. MediatR e AutoMapper passaram a ter licenciamento comercial em 2025. Precisamos de comportamentos transversais (validação, autorização, logging, transação).

## Decision
- `Result` / `Result<T>` com `Error(Code, Message, Type)`; `ErrorType ∈ { Validation, NotFound, Conflict, Forbidden, Unauthorized, Failure }`. Erros de validação carregam lista de falhas por campo.
- Mapeamento HTTP: Validation→400, Unauthorized→401, Forbidden→403, NotFound→404, Conflict→409, Failure→500 (sempre `ProblemDetails`, sem vazar detalhes internos).
- Interfaces próprias `ICommand<T>`, `IQuery<T>`, `ICommandHandler<TCommand,T>`, `IQueryHandler<TQuery,T>`, resolvidas por DI; comportamentos transversais por **decorators**.
- Mapeamento entidade→DTO manual (métodos de extensão ou projeções LINQ). Sem AutoMapper.
- Exceptions apenas para falhas inesperadas (bugs, infraestrutura), tratadas por middleware global que registra o erro e devolve `ProblemDetails` genérico.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Handlers próprios + decorators (escolhida) | Sem dependência/licença, explícito, rápido | Registro de decorators manual (ou via Scrutor) |
| MediatR | Popular, pipeline pronto | Licença comercial (desde 2025) — NEEDS VALIDATION dos termos atuais se reconsiderado |
| Exceptions para regras de negócio | Menos código | Fluxo implícito, custo de desempenho, difícil mapear para UI |
| Bibliotecas de Result (FluentResults, ErrorOr) | Prontas | Dependência extra para algo pequeno |

## Consequences
- Componentes Blazor e endpoints tratam `Result` de forma uniforme (helpers no Design System e em `Endpoints`).
- Teste de arquitetura garante que handlers retornam `Result`/`Result<T>`.

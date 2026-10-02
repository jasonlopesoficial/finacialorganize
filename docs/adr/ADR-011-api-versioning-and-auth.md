# ADR-011 — Versionamento e autenticação da API REST

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
A UI Blazor (Interactive Server) consome a Application in-process, mas o produto precisa de API REST versionada e documentada para PWA/mobile e integrações futuras. O workspace é o tenant e deve ser explícito para facilitar autorização.

## Decision
- Minimal APIs agrupadas por módulo, prefixo **`/api/v1/workspaces/{workspaceId}/...`**; recursos de usuário/conta em `/api/v1/me/...`; webhooks em `/webhooks/...` (fora do versionamento de API pública).
- Versionamento por **segmento de URL** (`v1`). Mudança incompatível = `v2`, mantendo `v1` por período de depreciação documentado.
- OpenAPI via `Microsoft.AspNetCore.OpenApi` nativo; UI de documentação somente em Development/Staging.
- Erros em `ProblemDetails` (RFC 9457) gerados a partir do `Result`.
- **Autenticação MVP:** cookie da aplicação (primeira parte) + antiforgery em métodos mutáveis; CORS fechado.
- **Autenticação V2 (clientes externos/mobile):** tokens de acesso — opções OpenIddict ou bearer tokens do ASP.NET Core Identity; decisão em ADR futuro.
- Autorização: políticas por papel de workspace (`WorkspaceViewer`, `WorkspaceMember`, `WorkspaceAdmin`, `WorkspaceOwner`) aplicadas no handler (fonte da verdade) e no endpoint.
- Rate limiting por usuário e por IP.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| URL segment + workspace no path (escolhida) | Explícito, cacheável, fácil de autorizar e de testar isolamento | URLs mais longas |
| Header `api-version` | URLs limpas | Menos visível; ferramentas e cache mais complexos |
| Tenant implícito (`/api/v1/accounts`) | URLs curtas | Workspace escondido em estado de sessão; risco de confusão em usuários multi-workspace |
| Controllers MVC | Familiar | Mais cerimônia; Minimal APIs atendem |

## Consequences
- Diverge do exemplo `/api/v1/accounts` do prompt de produto (contradição C7 em `ANALYSIS.md`).
- Pacote `Asp.Versioning.Http` é opcional; o segmento fixo `v1` atende o MVP.
- Fonte: https://learn.microsoft.com/aspnet/core/fundamentals/openapi/overview

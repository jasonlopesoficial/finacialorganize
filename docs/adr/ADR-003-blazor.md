# ADR-003 — Blazor Web App com render mode Interactive Server

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
A UI é rica (grids, gráficos, dashboards, formulários) e manipula dados financeiros sensíveis. O time é .NET. O Blazor Web App oferece render modes Static SSR, Interactive Server, Interactive WebAssembly e Auto. As páginas de Identity precisam de Static SSR para manipular cookies HTTP.

## Decision
- **Interactive Server** global para o app autenticado e a área /admin.
- **Static SSR** para páginas de Identity (login, cadastro, confirmação, 2FA, recuperação de senha) e páginas públicas.
- Componentes chamam handlers da Application in-process (sem HTTP interno).

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Interactive Server (escolhida) | Dados ficam no servidor; carga inicial pequena; sem duplicar API para a UI; Syncfusion completo; uma única fronteira de autorização | Conexão SignalR por usuário; latência perceptível em redes ruins; memória por circuito; exige sticky sessions ao escalar; sem uso offline |
| Interactive WebAssembly | Escala no cliente; uso offline possível (PWA) | Download maior; toda chamada vira API pública; lógica sensível precisa ficar no servidor de qualquer forma |
| Auto | Melhor dos dois após o primeiro carregamento | Complexidade: componentes precisam funcionar nos dois modos e a API precisa existir para o modo WASM |
| SPA separada (React/Angular) | Ecossistema amplo | Duas pilhas, contratos duplicados, contraria a escolha de Syncfusion Blazor |

## Consequences
- Escala horizontal exige afinidade de sessão (sticky sessions) ou serviço gerenciado de SignalR; ver `07-architecture.md` §8.
- Reconexão de circuito precisa de UX adequada (overlay de reconexão customizado).
- PWA/mobile futuros consumirão a API REST `/api/v1` (ADR-011); a migração parcial para WASM/Auto continua possível por página.
- Fonte: https://learn.microsoft.com/aspnet/core/blazor/components/render-modes

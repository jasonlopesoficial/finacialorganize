# ADR-001 — Plataforma .NET 10 / C#

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
O produto é um SaaS financeiro com regras de cálculo críticas, UI rica e integrações (pagamento, e-mail, Open Finance, IA). A equipe domina C#. O ambiente local já possui o SDK 10.0.300. É necessário um runtime com suporte de longo prazo, tipagem forte, `decimal` nativo de 128 bits e ecossistema maduro para web, ORM e testes.

## Decision
Adotar **.NET 10 (LTS)** com **C# 14**, ASP.NET Core como host web e Central Package Management (`Directory.Packages.props`). `Nullable` habilitado e avisos tratados como erro nos projetos de produção.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| .NET 10 LTS (escolhida) | LTS (3 anos), `decimal` nativo, Blazor, EF Core, `TimeProvider`, `Guid.CreateVersion7`, desempenho | Ecossistema de UI web menor que JavaScript |
| .NET 8 LTS | Mais pacotes já validados | Suporte termina antes; perde recursos recentes |
| Node.js/TypeScript | Ecossistema de UI amplo | Sem tipo decimal nativo (risco em dinheiro); pilha diferente da expertise do time |
| Java/Spring | Maduro em finanças | Menor produtividade para o time; UI separada |

## Consequences
- Pacotes de terceiros precisam ser verificados quanto à compatibilidade com `net10.0` antes de entrar (ver ADR-004 e ADR-009).
- Atualizações de patch mensais do runtime fazem parte da rotina de manutenção (ver `24-deployment.md`).
- Fonte: política de suporte .NET — https://dotnet.microsoft.com/platform/support/policy/dotnet-core

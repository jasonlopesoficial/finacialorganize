# ADR-014 — Identificadores Guid v7 e tipos monetários

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
Precisamos de identificadores gerados na aplicação (antes do insert, para outbox, idempotência e FKs compostas), não enumeráveis em URLs e com boa localidade em índices B-tree. Valores monetários exigem exatidão absoluta.

## Decision
- **IDs:** `Guid` versão 7 via `Guid.CreateVersion7()` (.NET 9+), armazenados como `uuid`. Ordenáveis por tempo, reduzem fragmentação de índice frente ao Guid v4.
- **Dinheiro:** `decimal` em C#; `numeric(19,4)` no PostgreSQL; Value Object `Money(decimal Amount, string Currency)` com moeda ISO 4217; operações entre moedas diferentes lançam erro de domínio. Valores armazenados positivos; sinal derivado do tipo.
- **Taxas:** `numeric(12,8)` como fração, sempre acompanhadas da periodicidade (`Monthly`/`Yearly`). Value Object `Rate`.
- **Percentuais de indicadores:** `numeric(9,4)`.
- **Arredondamento:** precisão total no cálculo; 2 casas na materialização com `MidpointRounding.AwayFromZero`; resíduo de parcelamento na primeira parcela.
- **Datas:** `DateOnly` → `date`; instantes `DateTimeOffset` UTC → `timestamptz`.
- `float`/`double` proibidos em dinheiro e taxas (teste de arquitetura).

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Guid v7 (escolhida) | Gerado no app, ordenável, não enumerável | 16 bytes; timestamp embutido revela instante aproximado de criação |
| `bigint` identity | Compacto | Gerado pelo banco; enumerável em URLs |
| Guid v4 | Universal | Fragmentação de índice |
| ULID | Ordenável | Tipo não nativo |
| Centavos em `bigint` | Rápido, exato | Ruim para taxas e cálculos intermediários com mais casas |

## Consequences
- Conversores EF Core para `Money`/`Rate` (owned types ou propriedades primitivas + VO no domínio).
- Exibição sempre formatada por cultura (pt-BR: `R$ 1.234,56`).

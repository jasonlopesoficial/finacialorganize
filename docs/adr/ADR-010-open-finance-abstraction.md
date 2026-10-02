# ADR-010 — Abstração para Open Finance (`IBankConnectionProvider`)

- **Status:** Aceito (implementação na V2)
- **Data:** 2026-10-01

## Context
A digitação manual é a maior fonte de abandono em PFM. O Open Finance Brasil permite compartilhamento de dados com consentimento, mas participar diretamente exige autorização regulatória; o caminho usual é um agregador/provedor autorizado. Scraping de internet banking e armazenamento de credenciais bancárias são proibidos pelo produto.

## Decision
- Porta `IBankConnectionProvider` com: `ConnectInstitutionAsync`, `RefreshConsentAsync`, `RevokeConsentAsync`, `SyncAccountsAsync`, `SyncTransactionsAsync`, `SyncCreditCardsAsync`, `SyncLoansAsync`, `SyncInvestmentsAsync`.
- Entidades `BankConnection`, `BankConsent`, `BankAccount` com registro de consentimento (escopos, validade, revogação) e auditoria.
- Sincronização **assíncrona** por jobs; dados importados passam pela mesma deduplicação e categorização da importação de arquivos.
- Nenhum armazenamento de credenciais bancárias; apenas identificadores e tokens fornecidos pelo provedor, criptografados em repouso.
- Escolha do provedor (agregador autorizado) adiada para a V2.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Porta + agregador autorizado (escolhida) | Conformidade, menor esforço regulatório, troca de provedor possível | Custo por conexão; dependência do provedor |
| Participação direta no Open Finance | Controle total | Exige autorização do Banco Central e certificações — inviável no estágio atual |
| Scraping | — | Proibido pelo produto; risco legal e de segurança |

## Consequences
- Requisitos regulatórios, escopos de consentimento e prazos de validade são **NEEDS VALIDATION** na documentação oficial do Open Finance Brasil e do provedor escolhido (ver `19-open-finance.md`).
- Feature flag `OpenFinance` controla a liberação.

# Pendências e dependências para o lançamento

> Atualizado em 2026-10-05 (V1 e V2 sem dependência externa concluídas; ver `IMPLEMENTATION-PLAN.md`). Tudo o que o desenvolvimento não consegue resolver sozinho: decisões do responsável pelo produto, revisões externas e validações com dados reais.

## 1. Decisões de negócio e fornecedores

| Item | O que decidir | O que fica travado |
|---|---|---|
| ~~D1 Gateway de pagamento~~ | **Decidido em 2026-10-03: Stripe** (ADR-015) | Adaptador implementado (docs/13 §16). Falta: chaves de teste, preço de R$ 19,90 e segredo de webhook no `.env` local para homologar (T-058), depois staging (T-151) |
| ~~D3 Licença Syncfusion~~ | **Chave configurada no `.env` local (conferido em 2026-10-05)**, registrada na inicialização | Falta: confirmar a elegibilidade da licença Community (ou contratar a paga) e colocar a chave no `.env` do servidor de produção. A chave é ligada à versão principal do Syncfusion (hoje 35.x): atualizar a versão exige chave nova |
| ~~D7 Nuvem e hospedagem~~ | **Decidido em 2026-10-03: VPS KVM Hostinger em São Paulo** (ADR-016) | Infraestrutura pronta e ensaiada localmente (T-158, roteiro em `docs/24-deployment.md` §10). Falta: contratar o VPS (São Paulo), domínio, destino do backup fora do servidor e repositório no GitHub com os segredos do deploy |
| **D8 Provedor de e-mail** | Ex.: SES, SendGrid, Postmark | Envio real (confirmação, senha, convites, alertas, exportação). Hoje Mailpit local (T-152) |
| **Nome comercial e marca** | Nome, domínio e identidade definitiva | Página de vendas, e-mails e telas usam o codinome "FinancialApp" e uma marca provisória (trocar em `BrandInfo` e `BrandMark`) |
| **Convite aos testadores** | Quando e quem (T-098) | Marco MVP-α com usuários reais |

## 2. Revisão jurídica (NEEDS LEGAL VALIDATION)

- Termos de Uso e Política de Privacidade (hoje rascunhos marcados no app).
- Textos da página de vendas, do teste grátis com cartão e do cancelamento.
- Aviso de simulação do planejador de dívidas e do diagnóstico (não é recomendação financeira; CVM).
- LGPD: escopo da exportação em espaços de terceiros, prazo de 30 dias de carência, o que é retido (cobrança, auditoria, consentimentos) e por quanto tempo.
- Antecipação de dívidas (CDC art. 52 §2º) e avisos sobre limites de juros (cheque especial, rotativo).

## 3. Validações com dados ou especialistas (NEEDS VALIDATION)

- **Extratos reais:** leitores de OFX e CSV e o normalizador de comerciantes foram testados com arquivos fictícios. Testar com extratos dos principais bancos (Nubank, Itaú, Bradesco, Banco do Brasil, Caixa, Inter, Santander) e ajustar.
- **Dicionário de comerciantes:** lista inicial curada; revisar com amostras reais.
- **Faixas do diagnóstico e da saúde financeira:** referências educacionais propostas pelo produto; revisar com especialista em educação financeira.
- **Regras regulatórias citadas como aviso:** teto do cheque especial e do rotativo do cartão.
- **CSP:** remover `'unsafe-inline'` de estilos quando o Syncfusion permitir.

## 4. Lacunas técnicas conhecidas (não bloqueiam o MVP-β)

- Testes de componente (bUnit) e de ponta a ponta automatizados (Playwright) das telas; hoje a UI é validada manualmente no contêiner a cada fase.
- Exportação de dados não inclui registros já excluídos logicamente (só os ativos).
- Importação: extrato de conta em OFX, CSV e Excel; fatura de cartão importada por arquivo ainda não.
- Teste de intrusão externo antes do lançamento público (ver `docs/SECURITY-REVIEW.md`).
- Disco cifrado no VPS para os anexos (ADR-017, NEEDS VALIDATION) e, se a Stripe exigir, cliente próprio do novo dono após transferência de propriedade (FIN-013, NEEDS VALIDATION).

## 5. Marco MVP-β (T-160)

Depende de D1, D7 (deploy) e da revisão jurídica. Com eles resolvidos: ativar gateway em staging, provedor de e-mail, deploy, teste de ponta a ponta completo e lançamento controlado.

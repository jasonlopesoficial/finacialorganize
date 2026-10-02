# 12 — LGPD e Privacidade

> Status: proposta técnica (2026-10-01). **Este documento não é parecer jurídico.** Toda base legal, prazo de retenção e texto de consentimento aqui proposto está marcado **NEEDS LEGAL VALIDATION** e deve ser revisado por advogado especializado antes do lançamento.
> Fonte primária: Lei nº 13.709/2018 (LGPD) — https://www.planalto.gov.br/ccivil_03/_ato2015-2018/2018/lei/l13709.htm · Regulamentações da ANPD — https://www.gov.br/anpd/pt-br/acesso-a-informacao/institucional/atos-normativos/regulamentacoes_anpd

## 1. Princípios aplicados (LGPD art. 6º)

| Princípio | Aplicação no produto |
|---|---|
| Finalidade / adequação | Cada dado coletado tem finalidade descrita no inventário (§3). |
| Necessidade (minimização) | Não coletamos dados de cartão (tokenização), credenciais bancárias, CPF salvo se exigido (§3.1), dados de saúde, biometria. |
| Livre acesso / transparência | Painel "Privacidade" com dados, consentimentos, exportação e exclusão. |
| Qualidade | Usuário edita seus dados; importações passam por revisão. |
| Segurança / prevenção | Ver [11-security](11-security.md). |
| Não discriminação | Indicadores de saúde financeira são informativos; não usados para decisões sobre o titular (crédito, preço). |
| Responsabilização | `AuditLog`, registro de consentimentos versionados, RIPD. |

## 2. Papéis

| Agente | Papel proposto | Observação |
|---|---|---|
| Empresa operadora do SaaS | **Controlador** dos dados de cadastro, cobrança, uso e dos dados financeiros inseridos pelos titulares | **NEEDS LEGAL VALIDATION**: em workspace familiar, o Owner insere dados de terceiros (cônjuge, dependentes) — avaliar se o titular-usuário atua como controlador em contexto doméstico (art. 4º, I exclui tratamento por pessoa natural para fins exclusivamente particulares e não econômicos). |
| Gateway de pagamento | Operador ou controlador independente (dados de pagamento) — **NEEDS LEGAL VALIDATION** | Gateways costumam atuar como controladores dos dados de cartão. |
| Provedor de cloud/hosting | Operador | — |
| Provedor de e-mail transacional | Operador | — |
| Provedor de IA (futuro) | Operador | Transferência internacional provável. |
| Agregador Open Finance (futuro) | A definir conforme contrato e papel regulatório | Ver [19-open-finance](19-open-finance.md). |
| Encarregado (DPO) | Pessoa ou serviço indicado pelo controlador (art. 41) | Identidade e contato publicados na política de privacidade. Verificar dispensa para agentes de pequeno porte (Resolução CD/ANPD nº 2/2022) — **NEEDS LEGAL VALIDATION**. |

## 3. Inventário de dados

Legenda de base legal (art. 7º): **CTR** execução de contrato (V) · **OBL** obrigação legal/regulatória (II) · **LEG** legítimo interesse (IX) · **CON** consentimento (I) · **DIR** exercício regular de direitos (VI) · **CRE** proteção do crédito (X). **Todas as bases abaixo: NEEDS LEGAL VALIDATION.**

| Categoria | Dados | Finalidade | Base proposta | Retenção proposta | Local |
|---|---|---|---|---|---|
| Cadastro | Nome, e-mail, hash de senha, data de aceite dos termos | Criar e manter conta | CTR | Enquanto a conta existir + carência de exclusão (30 dias) | PostgreSQL |
| Segurança da conta | Segredo TOTP, recovery codes, histórico de login (IP, user agent, data) | Autenticar, prevenir fraude | CTR / LEG | Logs de acesso: **6 meses** (Marco Civil da Internet, Lei 12.965/2014, art. 15) — NEEDS LEGAL VALIDATION | PostgreSQL / logs |
| Perfil financeiro (onboarding) | Faixa/valor de renda, tipo de renda, nº de dependentes, objetivos | Diagnóstico e personalização | CTR | Enquanto a conta existir | PostgreSQL |
| Dados financeiros do workspace | Contas, transações, cartões (nome/limite, **sem** PAN), dívidas, metas, orçamentos, patrimônio, anexos | Prestar o serviço principal | CTR | Enquanto o workspace existir + carência | PostgreSQL / object storage |
| Dados de terceiros em workspaces | Nomes de membros/dependentes, transações atribuídas a eles | Gestão financeira familiar | CTR (do membro com login) / LEG ou consentimento do responsável (dependente) | Idem workspace | PostgreSQL |
| Cobrança | Customer id, subscription id, token/id do meio de pagamento, bandeira, últimos 4, validade, histórico de cobranças | Cobrar a assinatura | CTR | Registros de cobrança: **5 anos** após o fato gerador (prazos fiscais/tributários — NEEDS LEGAL VALIDATION) | PostgreSQL |
| Documento fiscal | CPF/CNPJ do pagador (somente se exigido pelo gateway ou para NFS-e) | Emissão fiscal, antifraude | OBL / CTR | 5 anos (NEEDS LEGAL VALIDATION) | PostgreSQL (criptografado) |
| Comunicação | Preferências de notificação, e-mails enviados (metadados) | Notificar | CTR (transacionais) / CON (marketing) | Metadados de envio: 12 meses | PostgreSQL / provedor de e-mail |
| Consentimentos | Tipo, versão do texto, data, IP hash, revogação | Comprovar consentimento | OBL / DIR | Enquanto a conta existir + 5 anos (prova — NEEDS LEGAL VALIDATION) | PostgreSQL |
| Auditoria | Ações críticas (ver [11-security §17](11-security.md)) | Segurança, responsabilização | LEG / DIR | 5 anos (NEEDS LEGAL VALIDATION) | PostgreSQL |
| Analytics de produto | Eventos de uso **sem** valores financeiros (ex.: `FirstTransactionCreated`) | Melhorar o produto | LEG (com opt-out) | 24 meses, agregados após | Ferramenta de analytics (a definir) |
| Open Finance (futuro) | Consentimento, contas, transações, cartões, empréstimos, investimentos sincronizados | Automatizar registros | CON (consentimento específico do ecossistema) | Até revogação do consentimento + carência | PostgreSQL |
| IA (futuro) | Resultados estruturados dos engines e pergunta do usuário | Explicações em linguagem natural | CON (opt-in) / CTR — NEEDS LEGAL VALIDATION | Conversas: 90 dias (proposta) | Provedor de IA (operador) |

### 3.1 Dados que **não** coletamos

Número completo de cartão, CVV, senha bancária, credenciais de internet banking, dados biométricos, dados de saúde. Categorias de transação como "Saúde" descrevem gastos e **não** são, por si, dado pessoal sensível no sentido do art. 5º, II — mas descrições livres podem revelar informações sensíveis (ex.: nome de clínica, igreja, sindicato). Tratamento: não usar descrições para perfilamento, não enviar a terceiros além dos operadores necessários, e cobrir no RIPD. **NEEDS LEGAL VALIDATION**.

## 4. Direitos do titular (art. 18) — como o produto atende

| Direito | Funcionalidade | Prazo-alvo |
|---|---|---|
| Confirmação e acesso (I, II) | Página "Meus dados" + `ExportMyData` | Imediato (export assíncrono ≤ 24 h) |
| Correção (III) | Edição de perfil e dos registros | Imediato |
| Anonimização, bloqueio ou eliminação de desnecessários (IV) | `DeleteMyAccount`; exclusão de registros individuais | Ver §5.2 |
| Portabilidade (V) | `ExportMyData` em formato estruturado (JSON + CSV) | ≤ 24 h. Regulamentação específica de portabilidade pela ANPD — NEEDS LEGAL VALIDATION |
| Eliminação de dados tratados com consentimento (VI) | `RevokeConsent` + expurgo dos dados dependentes do consentimento (IA, Open Finance, marketing) | ≤ 15 dias |
| Informação sobre compartilhamento (VII) | Lista de suboperadores na política de privacidade e no painel | Contínuo |
| Informação sobre não consentir (VIII) | Telas de consentimento explicam consequências | Contínuo |
| Revogação do consentimento (IX) | `RevokeConsent` | Imediato |
| Revisão de decisões automatizadas (art. 20) | O produto não toma decisões automatizadas que afetem interesses do titular (crédito, preço); recomendações são simulações explicáveis | — |

Canal alternativo: e-mail do encarregado. Prazo legal de resposta a requisições — **NEEDS LEGAL VALIDATION** (art. 19 menciona 15 dias para declaração completa).

### 5.1 `ExportMyData`

- Solicitação autenticada (reautenticação exigida: senha ou 2FA).
- Job assíncrono gera arquivo `.zip` com:
  - `profile.json` (cadastro, preferências, consentimentos);
  - por workspace em que o titular é **Owner**: `accounts.csv`, `transactions.csv`, `credit_cards.csv`, `debts.csv`, `goals.csv`, `budgets.csv`, `assets.csv`, `liabilities.csv` + `workspace.json` (completo, estruturado);
  - por workspace em que é membro não-Owner: apenas registros criados por ele (`CreatedByUserId`) e seus dados de associação — **NEEDS LEGAL VALIDATION** (dados compartilhados de outros titulares);
  - `billing.json` (histórico de assinatura/cobranças sem tokens).
- Link de download autenticado, expira em 7 dias, uso registrado no `AuditLog`. Notificação por e-mail quando pronto.
- Disponível mesmo com assinatura `Suspended`/`Expired`.

### 5.2 `DeleteMyAccount`

Fluxo:
1. Reautenticação + confirmação explícita (digitar e-mail/frase) + oferta de exportar antes.
2. Se o usuário é **Owner de workspace familiar com outros membros**: deve transferir a propriedade ou excluir o workspace (bloqueio até decidir).
3. Assinaturas pagas pelo usuário são canceladas no gateway (`CancelSubscription`).
4. Conta entra em **carência de 30 dias** (`PendingDeletion`): login bloqueado exceto para cancelar a exclusão; e-mail de confirmação com link de cancelamento.
5. Após a carência, job executa:
   - exclusão física dos dados financeiros dos workspaces exclusivos do usuário (inclusive anexos no storage);
   - em workspaces compartilhados (não-Owner), registros permanecem (pertencem ao workspace), mas `CreatedByUserId` é preservado como referência a um usuário **anonimizado** ("Ex-membro");
   - anonimização do registro de usuário (nome → "Usuário removido", e-mail → hash irreversível, remoção de 2FA/sessões);
   - **retenção por obrigação legal**: registros de cobrança/fiscais, consentimentos e auditoria são mantidos pelo prazo de §3, desvinculados de dados financeiros e com acesso restrito (art. 16, I);
   - logs de acesso mantidos pelo prazo do Marco Civil (art. 15).
6. Backups: dados excluídos expiram naturalmente com a rotação de backups (prazo informado na política de privacidade — ver [24-deployment](24-deployment.md)); não há restauração seletiva para recriar dados excluídos.

### 5.3 `RevokeConsent`

| Consentimento | Efeito da revogação |
|---|---|
| Termos de uso / política de privacidade (aceite contratual) | Não "revogável" isoladamente: equivale a encerrar a conta (`DeleteMyAccount`). |
| Marketing | Para de enviar comunicações promocionais imediatamente. |
| IA (assistente) | Desativa o assistente; histórico de conversas apagado em ≤ 15 dias; solicitação de exclusão ao provedor conforme contrato. |
| Open Finance | Revoga o consentimento no provedor (`RevokeConsent` do `IBankConnectionProvider`), interrompe sincronização; usuário escolhe manter ou excluir os dados já importados (**NEEDS LEGAL VALIDATION** do padrão). |
| Analytics opcional | Para de coletar eventos do usuário. |

## 6. Consentimentos registrados e versionamento

Tabela `consent_record`: `id`, `user_id`, `consent_type` (`TermsOfService`, `PrivacyPolicy`, `Marketing`, `AiAssistant`, `OpenFinance`, `ProductAnalytics`), `document_version` (ex.: `privacy-2026-10-01`), `granted_at`, `revoked_at`, `ip_hash`, `user_agent`, `source` (Signup, Settings, Onboarding).

Regras:
- Textos legais versionados (tabela `legal_document` com conteúdo e hash). Nova versão material de termos/política → exigir novo aceite no próximo login.
- Consentimentos são **granulares**, **desmarcados por padrão** e separados do aceite dos termos (art. 8º, §4º veda autorizações genéricas).
- Consentimento de Open Finance segue regras próprias do ecossistema (duração, escopo) — ver [19-open-finance](19-open-finance.md).

## 7. Menores de idade (art. 14)

Tratamento de dados de crianças e adolescentes deve ser feito em seu melhor interesse; dados de crianças exigem consentimento específico e em destaque de pelo menos um dos pais ou responsável (art. 14, §1º).

Proposta (ver [ANALYSIS](ANALYSIS.md) §3):
- Login **apenas para maiores de 18 anos** (declaração no cadastro).
- Dependentes menores aparecem como **pessoas cadastradas sem login** no workspace (ex.: nome/apelido para atribuir gastos com "Filhos"), com orientação para usar apelidos e não inserir dados desnecessários.
- Coleta mínima: sem data de nascimento completa, sem documento.
- **NEEDS LEGAL VALIDATION**: se o simples registro de nome/apelido e gastos atribuídos a um menor exige consentimento do responsável e como coletá-lo (o Owner é tipicamente o responsável).

## 8. Workspaces familiares — transparência

- Todos os membros veem os dados financeiros do workspace conforme papel ([11-security §7](11-security.md)). Isso é informado **antes** de aceitar o convite ("Ao entrar, o que você registrar será visível para os demais membros").
- Convite por e-mail coleta apenas e-mail do convidado; convites expiram (7 dias) e são excluídos após 30 dias.
- Saída de membro: registros criados por ele permanecem no workspace (pertencem ao workspace); dados pessoais de perfil não ficam visíveis após a saída.
- Mudanças de papel e remoções são notificadas ao afetado e auditadas.

## 9. Logs, analytics e retenção

- Logs de aplicação: sem dados financeiros detalhados (ver [11-security §16](11-security.md)); retenção 30–90 dias conforme ambiente.
- Inbox de webhooks: payload bruto mantido 90 dias para reprocessamento/reconciliação e depois expurgado (metadados mantidos com o registro de cobrança).
- Analytics de produto separado de dados financeiros: eventos com `workspace_id` pseudonimizado e sem valores (métricas em [25-roadmap]/[01-product-requirements]).

## 10. Transferência internacional (art. 33)

Provedores prováveis fora do Brasil: cloud (se região não-BR), provedor de e-mail, provedor de IA, error tracking. Requisitos:
- Preferir região Brasil para banco e storage.
- Mapear cada suboperador com país e mecanismo de transferência (cláusulas-padrão contratuais da ANPD — Resolução CD/ANPD nº 19/2024 — **NEEDS LEGAL VALIDATION**).
- IA: enviar somente dados estruturados mínimos, sem nome/e-mail; provedores com opção de **não** treinar com dados do cliente e retenção zero/limitada — **NEEDS VALIDATION** por provedor.

## 11. Suboperadores previstos

| Suboperador | Categoria | Dados | Status |
|---|---|---|---|
| Gateway de pagamento (Mercado Pago ou Stripe) | Pagamentos | Nome, e-mail, dados de cartão (direto no gateway), CPF se exigido | D1 em [ANALYSIS](ANALYSIS.md) |
| Cloud/hosting | Infraestrutura | Todos (criptografados em repouso) | D7 |
| E-mail transacional | Comunicação | Nome, e-mail, conteúdo das mensagens | D8 |
| Error tracking / observabilidade | Operação | Metadados técnicos, sem dados financeiros | D9 |
| Provedor de IA | Assistente (V2) | Resultados estruturados pseudonimizados | Futuro |
| Agregador Open Finance | Integração bancária (V2) | Dados financeiros sob consentimento | Futuro |

A lista pública deve ser mantida atualizada na política de privacidade.

## 12. RIPD / DPIA

Recomendado elaborar **Relatório de Impacto à Proteção de Dados (RIPD)** (art. 5º, XVII e art. 38) antes do lançamento, dado o volume de dados financeiros, workspaces familiares (dados de terceiros e possivelmente menores) e uso futuro de IA e Open Finance. Revisar o RIPD a cada nova integração (IA, Open Finance).

## 13. Registro das operações (art. 37)

O inventário do §3 é a base do registro de operações de tratamento. Mantê-lo neste arquivo e revisar a cada épico que introduza dados novos (checklist do Definition of Done para features com dados pessoais novos).

## 14. Pendências jurídicas (NEEDS LEGAL VALIDATION)

1. Bases legais de cada categoria do inventário.
2. Papel do Owner em workspaces familiares (controlador doméstico?).
3. Prazos de retenção fiscal/cobrança e de auditoria.
4. Dados de dependentes menores.
5. Exportação de dados compartilhados em workspaces.
6. Cláusulas de transferência internacional por suboperador.
7. Dispensa/necessidade de encarregado como agente de pequeno porte.
8. Prazos de atendimento a requisições do titular.
9. Textos de termos de uso, política de privacidade e consentimentos.
10. Enquadramento de recomendações financeiras (CVM) — fora da LGPD, mas no mesmo pacote de revisão jurídica (ver [ANALYSIS](ANALYSIS.md) C12).

# 26 — Backlog de Produto

> Status: v1 · 2026-10-01. Fonte: Prompt Mestre §55–§57, `docs/ANALYSIS.md`, `25-roadmap.md`.
> Convenções: histórias `FIN-###` (numeração global e estável — nunca reutilizar um ID), épicos `EPIC-###`.
> **Prioridade:** P0 = Must (bloqueia a release) · P1 = Should · P2 = Could · P3 = Won't nesta release.
> **Releases:** `F0` (Fase 0), `MVP-α`, `MVP-β`, `V1`, `V2`.
> Critérios de aceite em Gherkin pt-BR (`Dado / Quando / Então / E`). Regras de negócio detalhadas em `06-business-rules.md`.
> Toda história herda a **Definition of Done** do `CLAUDE.md` (inclui teste de tenant isolation e autorização por papel quando toca dados financeiros).

## Sumário de épicos

| Épico | Nome | Release principal | Histórias |
|---|---|---|---|
| EPIC-001 | Authentication | MVP-α | FIN-001 – FIN-007 |
| EPIC-002 | Workspace | MVP-α | FIN-008 – FIN-013 |
| EPIC-003 | Subscription | MVP-α/β | FIN-014 – FIN-020 |
| EPIC-004 | Accounts | MVP-α | FIN-021 – FIN-024 |
| EPIC-005 | Transactions | MVP-α | FIN-025 – FIN-033 |
| EPIC-006 | Categories | MVP-α | FIN-034 – FIN-036 |
| EPIC-007 | Credit Cards | MVP-α | FIN-037 – FIN-043 |
| EPIC-008 | Budget | MVP-α | FIN-044 – FIN-048 |
| EPIC-009 | Recurring Transactions | MVP-α | FIN-049 – FIN-052 |
| EPIC-010 | Debts | MVP-β | FIN-053 – FIN-056 |
| EPIC-011 | Debt Planning | MVP-β/V1 | FIN-057 – FIN-063 |
| EPIC-012 | Cash Flow | MVP-β | FIN-064 – FIN-067 |
| EPIC-013 | Goals | V1 | FIN-068 – FIN-069 |
| EPIC-014 | Financial Health | V1 | FIN-070 – FIN-072 |
| EPIC-015 | Insights | V1/V2 | FIN-073 – FIN-075 |
| EPIC-016 | Reports | V1/V2 | FIN-076 – FIN-078 |
| EPIC-017 | Notifications | MVP-α/V1 | FIN-079 – FIN-081 |
| EPIC-018 | Open Finance | V2 | FIN-082 – FIN-084 |
| EPIC-019 | AI Assistant | V2 | FIN-085 – FIN-086 |
| EPIC-020 | Administration | MVP-β | FIN-087 – FIN-090 |
| EPIC-021 | Privacy/LGPD | MVP-α/β | FIN-091 – FIN-093 |
| EPIC-022 | Onboarding & Diagnóstico | MVP-β | FIN-094 – FIN-096 |
| EPIC-023 | Imports | MVP-β/V1 | FIN-097 – FIN-101 |
| EPIC-024 | Platform/Foundation | F0/MVP | FIN-102 – FIN-106 |
| EPIC-025 | Simulações "Posso comprar?" | V1 | FIN-107 – FIN-108 |
| EPIC-026 | Patrimônio & Reserva | V1 | FIN-109 – FIN-111 |
| EPIC-027 | Dashboard | MVP-α/V1 | FIN-112 – FIN-114 |

Total: **114 histórias** (F0/MVP-α/MVP-β: 78 · V1: 29 · V2: 7).

---

## EPIC-001 — Authentication

Cadastro, login, verificação de e-mail, recuperação de senha, 2FA e gestão de sessões com ASP.NET Core Identity. Responde à pré-condição de todas as perguntas: acesso seguro aos dados. Release: **MVP-α**.

### FIN-001 — Cadastro com e-mail e senha
- **Epic:** EPIC-001 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-102
- **Story:** Como visitante, quero criar uma conta com e-mail e senha para começar a organizar minhas finanças.
- **Description:** Formulário em Static SSR (Identity). Senha mínima de 12 caracteres, verificada contra lista de senhas comuns. Aceite de Termos e Política de Privacidade obrigatório (FIN-091). Não revelar se o e-mail já existe (mensagem neutra + e-mail informativo ao titular). Rate limiting por IP.
- **Acceptance Criteria:**
```gherkin
Cenário: Cadastro válido
  Dado que estou na página de cadastro
  Quando informo nome, e-mail válido, senha forte e aceito os termos
  Então minha conta é criada com e-mail não confirmado
  E recebo um e-mail de verificação
  E um AuditLog "UserRegistered" é registrado

Cenário: Senha fraca
  Quando informo uma senha com menos de 12 caracteres ou presente na lista de senhas comuns
  Então vejo a mensagem de validação correspondente e a conta não é criada

Cenário: E-mail já cadastrado
  Dado que o e-mail já pertence a um usuário
  Quando tento me cadastrar com ele
  Então vejo a mesma mensagem genérica de sucesso
  E o titular do e-mail recebe um aviso de tentativa de cadastro
```

### FIN-002 — Verificação de e-mail
- **Epic:** EPIC-001 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-001
- **Story:** Como usuário cadastrado, quero confirmar meu e-mail para ativar minha conta com segurança.
- **Description:** Token de uso único com expiração (24 h). Sem e-mail confirmado o usuário não acessa dados financeiros nem inicia trial. Reenvio limitado (rate limit).
- **Acceptance Criteria:**
```gherkin
Cenário: Confirmação bem-sucedida
  Dado que recebi o e-mail de verificação
  Quando clico no link dentro do prazo
  Então meu e-mail fica confirmado e sou direcionado à escolha do tipo de workspace

Cenário: Link expirado
  Quando clico em um link com mais de 24 horas
  Então vejo a opção de reenviar a verificação

Cenário: Acesso sem confirmação
  Dado que meu e-mail não foi confirmado
  Quando tento acessar qualquer página do app
  Então sou redirecionado à tela "Confirme seu e-mail"
```

### FIN-003 — Login com proteção contra força bruta
- **Epic:** EPIC-001 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-002
- **Story:** Como usuário, quero entrar com e-mail e senha para acessar meus workspaces.
- **Description:** Cookie seguro (`HttpOnly`, `Secure`, `SameSite=Lax`), lockout após 5 falhas por 15 min, rate limit por IP, mensagem de erro genérica. Login e falhas geram AuditLog.
- **Acceptance Criteria:**
```gherkin
Cenário: Login válido
  Quando informo credenciais corretas
  Então sou autenticado e levado ao último workspace utilizado
  E um AuditLog "LoginSucceeded" é registrado

Cenário: Bloqueio por tentativas
  Dado que errei a senha 5 vezes seguidas
  Quando tento novamente
  Então a conta fica bloqueada por 15 minutos
  E recebo um e-mail de alerta de segurança

Cenário: Mensagem genérica
  Quando informo e-mail inexistente ou senha errada
  Então vejo "E-mail ou senha inválidos" sem distinguir o motivo
```

### FIN-004 — Recuperação de senha
- **Epic:** EPIC-001 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-003
- **Story:** Como usuário, quero redefinir minha senha para recuperar o acesso quando a esquecer.
- **Description:** Token de uso único (1 h). Resposta neutra. Após redefinição, todas as sessões são invalidadas (security stamp).
- **Acceptance Criteria:**
```gherkin
Cenário: Redefinição
  Dado que solicitei a recuperação para meu e-mail
  Quando uso o link dentro de 1 hora e defino uma senha forte
  Então a senha é alterada
  E todas as minhas outras sessões são encerradas
  E recebo um e-mail confirmando a alteração

Cenário: Token reutilizado
  Quando uso novamente um link já utilizado
  Então vejo que o link é inválido
```

### FIN-005 — Autenticação em dois fatores (TOTP)
- **Epic:** EPIC-001 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-003
- **Story:** Como usuário, quero ativar 2FA com aplicativo autenticador para proteger meus dados financeiros.
- **Description:** QR code TOTP, códigos de recuperação (exibidos uma única vez, armazenados com hash). Obrigatório para `PlatformAdmin` (FIN-087).
- **Acceptance Criteria:**
```gherkin
Cenário: Ativar 2FA
  Quando escaneio o QR code e confirmo um código válido
  Então o 2FA fica ativo e recebo 10 códigos de recuperação
  E um AuditLog "TwoFactorEnabled" é registrado

Cenário: Login com 2FA
  Dado que tenho 2FA ativo
  Quando informo e-mail e senha corretos
  Então preciso informar o código TOTP ou um código de recuperação para entrar
```

### FIN-006 — Gerenciar sessões
- **Epic:** EPIC-001 · **Priority:** P2 · **Release:** MVP-β · **Dependencies:** FIN-003
- **Story:** Como usuário, quero encerrar todas as minhas sessões para me proteger se perder um dispositivo.
- **Description:** Ação "Sair de todos os dispositivos" atualiza o security stamp; circuitos Blazor ativos são revalidados periodicamente.
- **Acceptance Criteria:**
```gherkin
Cenário: Encerrar sessões
  Dado que estou logado em dois navegadores
  Quando aciono "Sair de todos os dispositivos" em um deles
  Então a outra sessão é encerrada em até 30 minutos (intervalo de revalidação)
  E um AuditLog "SessionsRevoked" é registrado
```

### FIN-007 — Alterar e-mail e senha
- **Epic:** EPIC-001 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-003
- **Story:** Como usuário, quero alterar meu e-mail e minha senha para manter meus dados de acesso atualizados.
- **Description:** Alteração de senha exige senha atual. Alteração de e-mail exige confirmação no novo endereço e aviso ao antigo. Ambas auditadas.
- **Acceptance Criteria:**
```gherkin
Cenário: Alterar e-mail
  Quando solicito a troca para um novo e-mail
  Então o novo e-mail só passa a valer após confirmação pelo link enviado a ele
  E o e-mail antigo recebe um aviso da alteração
  E um AuditLog "EmailChanged" é registrado após a confirmação
```

---

## EPIC-002 — Workspace

Workspace é o tenant lógico (Individual ou Familiar). Inclui convite básico de membros já no MVP (decisão C1). Release: **MVP-α** (transferência de propriedade na V1; recursos familiares avançados na V2).

### FIN-008 — Escolher tipo de workspace
- **Epic:** EPIC-002 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-002
- **Story:** Como novo usuário, quero escolher entre Finanças Individuais e Finanças Familiares para que o sistema se adapte à minha realidade.
- **Description:** Cria `Workspace` (`Individual`/`Family`), com o usuário como `Owner`, fuso `America/Sao_Paulo`, moeda BRL. Categorias padrão são semeadas (FIN-034).
- **Acceptance Criteria:**
```gherkin
Cenário: Criar workspace familiar
  Dado que confirmei meu e-mail e não possuo workspace
  Quando escolho "Finanças Familiares" e informo o nome "Família Lopes"
  Então um workspace do tipo Family é criado comigo como Owner
  E as categorias padrão são criadas para ele
  E sigo para a etapa de assinatura

Cenário: Nome obrigatório
  Quando tento criar o workspace sem nome
  Então vejo erro de validação
```

### FIN-009 — Convidar membro por e-mail
- **Epic:** EPIC-002 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-008
- **Story:** Como Owner ou Admin de um workspace familiar, quero convidar pessoas por e-mail para que cada uma tenha seu próprio login.
- **Description:** Convite com papel (`Admin`, `Member`, `Viewer`), token de uso único, expiração de 7 dias. Limite de membros conforme D10 (proposta: 6). Workspace Individual não permite convites. Nunca compartilhar senha.
- **Acceptance Criteria:**
```gherkin
Cenário: Enviar convite
  Dado que sou Owner do workspace "Família Lopes"
  Quando convido "conjuge@exemplo.com" como Member
  Então um convite pendente é criado e um e-mail é enviado
  E um AuditLog "InvitationSent" é registrado

Cenário: Member não pode convidar
  Dado que sou Member
  Quando tento convidar alguém
  Então recebo erro Forbidden

Cenário: Limite de membros
  Dado que o workspace já possui o número máximo de membros e convites pendentes
  Quando tento enviar um novo convite
  Então recebo erro de Conflict explicando o limite
```

### FIN-010 — Aceitar convite
- **Epic:** EPIC-002 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-009
- **Story:** Como pessoa convidada, quero aceitar o convite para acessar o workspace familiar com meu próprio login.
- **Description:** Se não tiver conta, cadastra-se (FIN-001) e o convite é vinculado ao e-mail confirmado. Membro convidado não paga assinatura (D2).
- **Acceptance Criteria:**
```gherkin
Cenário: Aceitar convite com conta existente
  Dado que recebi um convite válido para o meu e-mail
  Quando faço login e aceito o convite
  Então passo a ser membro do workspace com o papel definido
  E um AuditLog "InvitationAccepted" é registrado

Cenário: Convite para outro e-mail
  Dado que estou logado com e-mail diferente do convidado
  Quando abro o link do convite
  Então não consigo aceitá-lo e vejo a orientação para entrar com o e-mail correto

Cenário: Convite expirado ou revogado
  Quando abro um convite expirado ou revogado
  Então vejo que ele não é mais válido
```

### FIN-011 — Gerenciar papéis e remover membros
- **Epic:** EPIC-002 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-010
- **Story:** Como Owner, quero alterar papéis e remover membros para controlar quem acessa as finanças da família.
- **Description:** Matriz RBAC em `11-security.md`. O Owner não pode ser removido nem rebaixado. Admin não altera Owner nem outros Admins. Remoção encerra o acesso imediatamente (revalidação do `ITenantContext`). Dados criados pelo membro permanecem no workspace (`CreatedByUserId` preservado).
- **Acceptance Criteria:**
```gherkin
Cenário: Remover membro
  Dado que "Ana" é Member do workspace
  Quando o Owner remove "Ana"
  Então "Ana" perde o acesso ao workspace na próxima requisição ou revalidação do circuito
  E as transações criadas por "Ana" permanecem no workspace
  E um AuditLog "MemberRemoved" é registrado

Cenário: Viewer não altera dados
  Dado que sou Viewer
  Quando tento criar, editar ou excluir qualquer registro financeiro
  Então recebo erro Forbidden
```

### FIN-012 — Alternar entre workspaces
- **Epic:** EPIC-002 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-010
- **Story:** Como usuário que participa de mais de um workspace, quero alternar entre eles para ver cada contexto financeiro separadamente.
- **Description:** Seletor no topo da navegação. O workspace atual é uma preferência do usuário, revalidada contra `WorkspaceMember` a cada requisição/circuito.
- **Acceptance Criteria:**
```gherkin
Cenário: Alternar workspace
  Dado que participo de "Finanças pessoais" e "Família Lopes"
  Quando seleciono "Família Lopes"
  Então todas as telas passam a exibir apenas dados de "Família Lopes"

Cenário: Workspace sem associação
  Dado que fui removido de "Família Lopes"
  Quando tento acessá-lo por URL ou preferência salva
  Então sou redirecionado a um workspace válido e nenhum dado é exibido
```

### FIN-013 — Transferir propriedade do workspace
- **Epic:** EPIC-002 · **Priority:** P2 · **Release:** V1 · **Dependencies:** FIN-011, FIN-017
- **Story:** Como Owner, quero transferir a propriedade do workspace para outro adulto para que a família continue usando o sistema se eu sair.
- **Description:** Exige aceite do novo Owner e cadastro de meio de pagamento por ele (assinatura pertence ao workspace, pagador = Owner).
- **Acceptance Criteria:**
```gherkin
Cenário: Transferência aceita
  Dado que sou Owner e "Ana" é Admin
  Quando transfiro a propriedade e "Ana" aceita e cadastra seu meio de pagamento
  Então "Ana" passa a ser Owner e eu passo a Admin
  E a cobrança passa para o meio de pagamento de "Ana"
  E um AuditLog "OwnershipTransferred" é registrado
```

---

## EPIC-003 — Subscription

Assinatura de R$ 19,90/mês com trial de 30 dias condicionado a meio de pagamento tokenizado. Estado definido pelo backend via webhooks idempotentes. MVP-α usa `FakePaymentGateway`; MVP-β integra o gateway real (D1). Detalhes em `13-subscription-billing.md`.

### FIN-014 — Aceite de termos de assinatura
- **Epic:** EPIC-003 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-008, FIN-091
- **Story:** Como Owner, quero ver claramente preço, trial e regras de cobrança antes de cadastrar o cartão para decidir com segurança.
- **Description:** Tela informa: R$ 19,90/mês, 30 dias grátis, data da primeira cobrança, como cancelar. Aceite versionado (`ConsentRecord`).
- **Acceptance Criteria:**
```gherkin
Cenário: Exibir condições
  Quando chego à etapa de assinatura
  Então vejo o valor mensal, a duração do trial e a data prevista da primeira cobrança
  E só consigo prosseguir após aceitar os termos de assinatura
  E o aceite fica registrado com versão do documento, data e IP
```

### FIN-015 — Cadastrar meio de pagamento e iniciar trial
- **Epic:** EPIC-003 · **Priority:** P0 · **Release:** MVP-α (fake) / MVP-β (gateway real) · **Dependencies:** FIN-014, FIN-102
- **Story:** Como Owner, quero cadastrar meu cartão de forma segura para iniciar meus 30 dias gratuitos.
- **Description:** Cartão tokenizado no front-end pelo SDK do gateway; o servidor recebe apenas o token. Persistir somente provider, customer id, subscription id, token/id do meio de pagamento, bandeira, últimos 4 dígitos e validade. Validação do cartão no trial: NEEDS VALIDATION (C10). Um trial por pessoa/cartão (regra anti-abuso a confirmar).
- **Acceptance Criteria:**
```gherkin
Cenário: Trial iniciado
  Dado que aceitei os termos
  Quando informo um cartão válido no componente do gateway
  Então a assinatura é criada no gateway com status Trialing
  E TrialStartedAt e TrialEndsAt (30 dias) são registrados
  E recebo o e-mail "TrialStarted"
  E nenhum número completo de cartão ou CVV é armazenado ou logado

Cenário: Cartão recusado
  Quando o gateway recusa o cartão
  Então vejo mensagem amigável e posso tentar outro cartão
  E nenhum trial é iniciado
```

### FIN-016 — Processar webhooks do gateway com idempotência
- **Epic:** EPIC-003 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-015, FIN-106
- **Story:** Como plataforma, quero processar eventos do gateway de forma idempotente para manter o estado real da assinatura.
- **Description:** Endpoint público com verificação de assinatura/origem conforme documentação do gateway (NEEDS VALIDATION). Evento gravado em `payment_events` (inbox) com chave única `(provider, provider_event_id)`; processamento assíncrono. Eventos tratados: pagamento aprovado/recusado, assinatura criada/cancelada/pausada/retomada, meio de pagamento atualizado. Reconsulta do recurso no gateway antes de mudar estado.
- **Acceptance Criteria:**
```gherkin
Cenário: Pagamento aprovado
  Dado uma assinatura em Trialing
  Quando chega o evento de pagamento aprovado da primeira cobrança
  Então a assinatura passa a Active e NextBillingAt é atualizado
  E um Payment é registrado
  E o e-mail "PaymentApproved" é enviado

Cenário: Evento duplicado
  Dado que o evento "evt_123" já foi processado
  Quando o mesmo evento chega novamente
  Então a resposta é 200 e nenhum efeito é aplicado de novo

Cenário: Assinatura inválida
  Quando chega um webhook com assinatura inválida
  Então a resposta é 401 e o evento é registrado apenas em log de segurança
```

### FIN-017 — Ver assinatura e trocar meio de pagamento
- **Epic:** EPIC-003 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-015
- **Story:** Como Owner, quero ver o status da assinatura e trocar o cartão para evitar interrupção do serviço.
- **Description:** Mostrar status, fim do trial, próxima cobrança, histórico de pagamentos, cartão (bandeira + final). Troca via tokenização do gateway. Auditado.
- **Acceptance Criteria:**
```gherkin
Cenário: Trocar cartão
  Dado que minha assinatura está Active ou PastDue
  Quando cadastro um novo cartão
  Então o meio de pagamento é atualizado no gateway
  E vejo a nova bandeira e os últimos 4 dígitos
  E um AuditLog "PaymentMethodUpdated" é registrado

Cenário: Membro não vê dados de cobrança
  Dado que sou Member
  Quando acesso a página de assinatura
  Então vejo apenas o status geral, sem dados de cobrança
```

### FIN-018 — Cancelar assinatura
- **Epic:** EPIC-003 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-016
- **Story:** Como Owner, quero cancelar a assinatura facilmente para não ser cobrado novamente.
- **Description:** Cancelamento em até 2 cliques após confirmação. Durante o trial: acesso até `TrialEndsAt`, sem cobrança. Ativa: acesso até o fim do período pago. Pesquisa opcional de motivo. Após expirar: modo somente leitura + exportação por período definido em `12-lgpd.md`.
- **Acceptance Criteria:**
```gherkin
Cenário: Cancelar durante o trial
  Dado que estou em Trialing
  Quando cancelo a assinatura
  Então nenhuma cobrança será feita
  E mantenho acesso até TrialEndsAt
  E CanceledAt é registrado e recebo o e-mail "SubscriptionCanceled"

Cenário: Expiração
  Dado que a assinatura foi cancelada e o período terminou
  Quando acesso o workspace
  Então tenho acesso somente leitura e à exportação dos meus dados
```

### FIN-019 — Falha de cobrança e dunning
- **Epic:** EPIC-003 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-016, FIN-106
- **Story:** Como plataforma, quero tratar falhas de pagamento com avisos, novas tentativas e período de tolerância para reduzir churn involuntário.
- **Description:** Regra proposta (validar com o comportamento de retry do gateway): falha → `PastDue` + aviso; tolerância de 7 dias com acesso total; dias 8–14 acesso limitado (somente leitura); após 14 dias `Suspended`; após 60 dias sem regularização `Expired`. Regras exatas em `13-subscription-billing.md` (BR-SUB-*).
- **Acceptance Criteria:**
```gherkin
Cenário: Primeira falha
  Dado uma assinatura Active
  Quando chega o evento de pagamento recusado
  Então a assinatura passa a PastDue
  E recebo o e-mail "PaymentFailed" com link para atualizar o cartão

Cenário: Fim da tolerância
  Dado uma assinatura PastDue há mais de 14 dias
  Quando o job diário de dunning executa
  Então a assinatura passa a Suspended
  E o workspace fica somente leitura
  E recebo o e-mail "SubscriptionSuspended"

Cenário: Regularização
  Dado uma assinatura Suspended
  Quando o pagamento é aprovado
  Então a assinatura volta a Active e o acesso completo é restabelecido
```

### FIN-020 — E-mails do ciclo de trial
- **Epic:** EPIC-003 · **Priority:** P1 · **Release:** MVP-β · **Dependencies:** FIN-015, FIN-106
- **Story:** Como Owner em trial, quero ser avisado antes da primeira cobrança para não ser surpreendido.
- **Description:** E-mails `TrialEnding7Days`, `TrialEnding3Days`, `TrialEnding1Day` via job diário idempotente (um envio por tipo por assinatura).
- **Acceptance Criteria:**
```gherkin
Cenário: Aviso de 3 dias
  Dado que meu trial termina em 3 dias
  Quando o job de notificações executa
  Então recebo exatamente um e-mail "TrialEnding3Days" com valor e data da cobrança e link para cancelar
```

---

## EPIC-004 — Accounts

Contas financeiras (corrente, poupança, carteira, digital, investimento, dinheiro, outros). Responde "Onde meu dinheiro está?". Release: **MVP-α**.

### FIN-021 — Cadastrar conta financeira
- **Epic:** EPIC-004 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-008, FIN-103
- **Story:** Como membro com permissão de escrita, quero cadastrar minhas contas para saber onde está meu dinheiro.
- **Description:** Campos: nome, instituição (opcional), tipo, saldo inicial, data do saldo inicial, cor, ícone, status. Saldo inicial em `numeric(19,4)`; pode ser negativo (cheque especial).
- **Acceptance Criteria:**
```gherkin
Cenário: Nova conta corrente
  Quando cadastro "Nubank" do tipo Conta digital com saldo inicial de R$ 1.250,00 em 01/10/2026
  Então a conta aparece na lista com saldo atual de R$ 1.250,00
  E o evento de produto "FirstAccountCreated" é emitido se for a primeira conta do workspace

Cenário: Nome duplicado
  Dado que já existe a conta ativa "Nubank"
  Quando tento cadastrar outra conta ativa com o mesmo nome
  Então recebo erro de Conflict
```

### FIN-022 — Ver saldo por conta e consolidado
- **Epic:** EPIC-004 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-021, FIN-028
- **Story:** Como membro, quero ver o saldo de cada conta e o total consolidado para saber quanto tenho disponível.
- **Description:** Saldo = saldo inicial + efeitos de transações **pagas** (receitas, despesas, transferências, pagamentos de fatura). Mostrar também "saldo previsto do mês" (inclui pendentes). Contas arquivadas fora do consolidado por padrão.
- **Acceptance Criteria:**
```gherkin
Cenário: Saldo consolidado
  Dado as contas "Itaú" com R$ 2.000,00 e "Carteira" com R$ 150,00
  E uma despesa paga de R$ 300,00 no "Itaú"
  E uma despesa pendente de R$ 100,00 no "Itaú"
  Quando abro a lista de contas
  Então o saldo atual do "Itaú" é R$ 1.700,00
  E o saldo previsto do "Itaú" é R$ 1.600,00
  E o saldo consolidado atual é R$ 1.850,00
```

### FIN-023 — Ajuste de saldo (reconciliação)
- **Epic:** EPIC-004 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-022
- **Story:** Como membro, quero informar o saldo real do banco para corrigir diferenças sem apagar histórico.
- **Description:** Gera transação do tipo ajuste (receita ou despesa na categoria de sistema "Ajuste de saldo"), excluída de relatórios de gastos/receitas.
- **Acceptance Criteria:**
```gherkin
Cenário: Ajuste negativo
  Dado que o saldo calculado do "Itaú" é R$ 1.700,00
  Quando informo que o saldo real é R$ 1.650,00
  Então é criada uma transação de ajuste de R$ 50,00 de saída paga hoje
  E ela não aparece em "Despesas por categoria"
```

### FIN-024 — Arquivar conta
- **Epic:** EPIC-004 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-021
- **Story:** Como membro com permissão de escrita, quero arquivar contas que não uso mais para manter a lista limpa sem perder histórico.
- **Description:** Conta com transações não é excluída, apenas arquivada. Conta sem transações pode ser excluída (soft delete). Auditado.
- **Acceptance Criteria:**
```gherkin
Cenário: Arquivar conta com histórico
  Dado que a conta "Inter" possui transações
  Quando a arquivo
  Então ela some das listas padrão e do saldo consolidado
  E suas transações continuam nos relatórios do período
```

---

## EPIC-005 — Transactions

Receitas, despesas e transferências com competência, status, tags, observações. Responde "Para onde meu dinheiro está indo?". Release: **MVP-α** (anexos e divisão na V1).

### FIN-025 — Registrar despesa
- **Epic:** EPIC-005 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-021, FIN-034
- **Story:** Como usuário, quero cadastrar uma despesa para acompanhar meus gastos.
- **Description:** Campos: descrição, valor (> 0), data (vencimento/pagamento), data de competência (padrão = data), categoria/subcategoria, conta **ou** cartão, tags, observações, status (`Pending`/`Paid`). `CreatedByUserId` gravado. Valor armazenado positivo.
- **Acceptance Criteria:**
```gherkin
Cenário: Despesa paga
  Dado que possuo a conta "Itaú" e a categoria "Alimentação"
  Quando registro "Mercado" de R$ 250,30 em 05/10/2026 como paga
  Então a transação é salva com status Paid
  E o saldo do "Itaú" diminui R$ 250,30
  E "FirstTransactionCreated" é emitido se for a primeira do workspace

Cenário: Valor inválido
  Quando informo valor zero ou negativo
  Então vejo erro de validação e nada é salvo

Cenário: Conta de outro workspace
  Quando envio uma requisição com AccountId de outro workspace
  Então recebo NotFound e nada é salvo
```

### FIN-026 — Registrar receita
- **Epic:** EPIC-005 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-021, FIN-034
- **Story:** Como usuário, quero registrar minhas receitas para saber quanto entra por mês.
- **Description:** Mesmos campos da despesa, sem cartão. Categorias do tipo receita.
- **Acceptance Criteria:**
```gherkin
Cenário: Salário pendente
  Quando registro "Salário" de R$ 5.000,00 para 05/11/2026 como pendente na conta "Itaú"
  Então a receita aparece em "Contas a receber"
  E não altera o saldo atual, apenas o saldo previsto
```

### FIN-027 — Transferência entre contas
- **Epic:** EPIC-005 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-021
- **Story:** Como usuário, quero transferir dinheiro entre minhas contas sem que isso conte como receita ou despesa.
- **Description:** Duas pernas ligadas por `TransferGroupId`; editar/excluir uma afeta ambas. Contas de origem e destino diferentes e do mesmo workspace.
- **Acceptance Criteria:**
```gherkin
Cenário: Transferência
  Quando transfiro R$ 500,00 do "Itaú" para a "Poupança"
  Então o "Itaú" diminui R$ 500,00 e a "Poupança" aumenta R$ 500,00
  E o total de receitas e despesas do mês não muda

Cenário: Mesma conta
  Quando escolho a mesma conta como origem e destino
  Então vejo erro de validação
```

### FIN-028 — Marcar como paga e status derivado de atraso
- **Epic:** EPIC-005 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-025
- **Story:** Como usuário, quero marcar contas como pagas e ver as atrasadas para não perder vencimentos.
- **Description:** `Overdue` é derivado (Pending + data < hoje no fuso do workspace) — decisão C5. Pagar pode ajustar valor e data efetivos.
- **Acceptance Criteria:**
```gherkin
Cenário: Conta atrasada
  Dado uma despesa pendente com vencimento em 01/10/2026
  E hoje é 03/10/2026 no fuso do workspace
  Quando abro "Contas a pagar"
  Então a despesa aparece como atrasada

Cenário: Pagar com valor diferente
  Quando marco a conta de luz de R$ 180,00 como paga com R$ 183,40 em 04/10/2026
  Então o status vira Paid com valor R$ 183,40 e data de pagamento 04/10/2026
```

### FIN-029 — Listar e filtrar transações
- **Epic:** EPIC-005 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-025
- **Story:** Como usuário, quero filtrar minhas transações por período, conta, cartão, categoria, tag, status e membro para encontrar o que preciso.
- **Description:** `SfGrid` com paginação e filtragem **server-side**; padrão = mês corrente por competência. Totais do filtro (receitas, despesas, resultado).
- **Acceptance Criteria:**
```gherkin
Cenário: Filtro por categoria
  Dado 3 despesas de "Alimentação" e 2 de "Transporte" em outubro
  Quando filtro outubro e "Alimentação"
  Então vejo 3 transações e o total da soma delas

Cenário: Paginação
  Dado 500 transações no período
  Então a tela carrega no máximo 50 por página consultando o servidor
```

### FIN-030 — Editar e excluir transação
- **Epic:** EPIC-005 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-025
- **Story:** Como usuário, quero corrigir ou excluir lançamentos para manter meus dados certos.
- **Description:** Concorrência otimista (`xmin`). Exclusão = soft delete. Em parcelas/recorrências, escolher "somente esta" ou "esta e as seguintes". Exclusões auditadas.
- **Acceptance Criteria:**
```gherkin
Cenário: Edição concorrente
  Dado que dois membros abriram a mesma transação
  Quando o segundo salva após o primeiro
  Então recebe erro de Conflict e vê os dados atualizados

Cenário: Exclusão
  Quando excluo uma despesa paga
  Então ela some das listas e dos saldos
  E permanece no banco com IsDeleted = true e AuditLog "TransactionDeleted"
```

### FIN-031 — Tags e observações
- **Epic:** EPIC-005 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-025
- **Story:** Como usuário, quero adicionar tags e observações às transações para agrupar gastos que atravessam categorias (ex.: "viagem-praia").
- **Description:** Tags por workspace, únicas por nome (case-insensitive), criação inline.
- **Acceptance Criteria:**
```gherkin
Cenário: Filtrar por tag
  Dado despesas de "Alimentação" e "Transporte" com a tag "viagem-praia"
  Quando filtro pela tag
  Então vejo todas elas e o total da viagem
```

### FIN-032 — Anexos em transações
- **Epic:** EPIC-005 · **Priority:** P2 · **Release:** V1 · **Dependencies:** FIN-025
- **Story:** Como usuário, quero anexar comprovantes às transações para guardar provas de pagamento.
- **Description:** PDF/JPG/PNG até 10 MB, armazenamento de objetos privado, validação de tipo real (magic bytes), URL temporária assinada.
- **Acceptance Criteria:**
```gherkin
Cenário: Anexo inválido
  Quando envio um executável renomeado para .pdf
  Então o upload é rejeitado
```

### FIN-033 — Dividir transação em categorias
- **Epic:** EPIC-005 · **Priority:** P2 · **Release:** V1 · **Dependencies:** FIN-025
- **Story:** Como usuário, quero dividir uma compra entre categorias (ex.: mercado com itens de limpeza) para que o orçamento fique correto.
- **Description:** Itens de divisão cuja soma deve ser exatamente o valor total.
- **Acceptance Criteria:**
```gherkin
Cenário: Soma divergente
  Dado uma compra de R$ 300,00
  Quando divido em R$ 200,00 Alimentação e R$ 90,00 Casa
  Então vejo erro informando a diferença de R$ 10,00
```

---

## EPIC-006 — Categories

Categorias e subcategorias padrão e personalizadas. Release: **MVP-α**.

### FIN-034 — Categorias padrão
- **Epic:** EPIC-006 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-008
- **Story:** Como novo usuário, quero começar com categorias prontas para registrar gastos sem configurar nada.
- **Description:** Seed por workspace: Moradia, Alimentação, Transporte, Saúde, Educação, Lazer, Assinaturas, Compras, Filhos, Pets, Impostos, Dívidas, Investimentos, Outros (despesa) e Salário, Renda extra, Rendimentos, Outros (receita), com subcategorias sugeridas e marcação de **essencial/não essencial** (usada pelos engines). Categorias de sistema (ex.: "Ajuste de saldo") não editáveis.
- **Acceptance Criteria:**
```gherkin
Cenário: Seed ao criar workspace
  Quando um workspace é criado
  Então ele recebe as categorias padrão com flag de essencialidade
  E elas pertencem somente a esse workspace
```

### FIN-035 — Criar e editar categorias e subcategorias
- **Epic:** EPIC-006 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-034
- **Story:** Como Owner/Admin/Member, quero criar categorias e subcategorias para refletir meu jeito de organizar gastos.
- **Description:** Hierarquia de 2 níveis. Nome único por pai e tipo. Cor, ícone, essencialidade.
- **Acceptance Criteria:**
```gherkin
Cenário: Subcategoria
  Quando crio a subcategoria "Delivery" em "Alimentação"
  Então posso usá-la em transações e orçamentos

Cenário: Terceiro nível
  Quando tento criar uma subcategoria dentro de "Delivery"
  Então recebo erro de validação
```

### FIN-036 — Arquivar categoria com remapeamento
- **Epic:** EPIC-006 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-035
- **Story:** Como usuário, quero arquivar uma categoria e mover seus lançamentos para outra para reorganizar sem perder dados.
- **Description:** Arquivar não apaga; remapeamento opcional em lote, auditado.
- **Acceptance Criteria:**
```gherkin
Cenário: Arquivar com remapeamento
  Dado 10 transações em "Lanches"
  Quando arquivo "Lanches" escolhendo mover para "Alimentação > Delivery"
  Então as 10 transações passam para "Delivery"
  E "Lanches" não aparece mais para novos lançamentos
```

---

## EPIC-007 — Credit Cards

Cartões, faturas, compras parceladas e limite. Release: **MVP-α**.

### FIN-037 — Cadastrar cartão de crédito
- **Epic:** EPIC-007 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-021
- **Story:** Como usuário, quero cadastrar meus cartões para controlar faturas e limite.
- **Description:** Campos: nome, bandeira, limite, dia de fechamento (1–31), dia de vencimento (1–31), conta de pagamento padrão. Dias inexistentes no mês usam o último dia do mês. Não armazena dados do plástico (apenas apelido).
- **Acceptance Criteria:**
```gherkin
Cenário: Novo cartão
  Quando cadastro "Visa Itaú" com limite R$ 8.000,00, fechamento dia 3 e vencimento dia 10
  Então o cartão aparece com limite disponível de R$ 8.000,00 e a fatura atual vazia
```

### FIN-038 — Compra no cartão vai para a fatura correta
- **Epic:** EPIC-007 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-037, FIN-025
- **Story:** Como usuário, quero que minhas compras no cartão caiam na fatura certa para prever quanto pagarei.
- **Description:** Compra com data **até** o dia de fechamento entra na fatura que fecha naquele mês; após o fechamento, na seguinte (regra BR-CARD a confirmar em `06-business-rules.md`). Faturas criadas sob demanda. Despesa reconhecida na competência da compra.
- **Acceptance Criteria:**
```gherkin
Cenário: Compra antes do fechamento
  Dado um cartão com fechamento dia 3 e vencimento dia 10
  Quando registro compra de R$ 200,00 em 02/10/2026
  Então ela entra na fatura com vencimento em 10/10/2026

Cenário: Compra após o fechamento
  Quando registro compra de R$ 200,00 em 04/10/2026
  Então ela entra na fatura com vencimento em 10/11/2026
```

### FIN-039 — Compra parcelada gera parcelas futuras
- **Epic:** EPIC-007 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-038
- **Story:** Como usuário, quero lançar uma compra parcelada uma única vez para que todas as parcelas apareçam nas faturas futuras.
- **Description:** `InstallmentEngine` gera N parcelas; centavos de diferença na **primeira** parcela; cada parcela com competência no mês da sua fatura (configurável: competência da compra × da parcela — decisão em `06-business-rules.md`). Parcelas entram na projeção de fluxo de caixa.
- **Acceptance Criteria:**
```gherkin
Cenário: Notebook em 10x
  Dado um cartão com fechamento dia 3 e vencimento dia 10
  Quando registro "Notebook" de R$ 6.000,00 em 10x em 15/10/2026
  Então são geradas 10 parcelas de R$ 600,00
  E a primeira está na fatura de 10/11/2026 e a última na de 10/08/2027
  E o limite disponível diminui R$ 6.000,00

Cenário: Arredondamento
  Quando registro R$ 100,00 em 3x
  Então as parcelas são R$ 33,34, R$ 33,33 e R$ 33,33
```

### FIN-040 — Visualizar fatura atual e próximas
- **Epic:** EPIC-007 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-039
- **Story:** Como usuário, quero ver a fatura atual e as próximas para me planejar.
- **Description:** Estados da fatura: Aberta, Fechada, Paga, Parcialmente paga, Vencida (derivada). Total, itens, parcelas, data de fechamento e vencimento.
- **Acceptance Criteria:**
```gherkin
Cenário: Próximas faturas
  Dado o notebook parcelado em 10x
  Quando abro o cartão
  Então vejo a fatura atual e as próximas 12 com seus totais previstos
```

### FIN-041 — Pagar fatura sem dupla contagem
- **Epic:** EPIC-007 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-040, FIN-027
- **Story:** Como usuário, quero registrar o pagamento da fatura a partir de uma conta para manter saldos corretos.
- **Description:** Pagamento de fatura é movimentação (`CardPayment`) conta → cartão; **não** é despesa. Pagamento parcial permitido (saldo remanescente informado; rotativo vira dívida opcional — ver C8).
- **Acceptance Criteria:**
```gherkin
Cenário: Pagamento total
  Dado uma fatura de R$ 1.200,00 composta de despesas já contabilizadas
  Quando pago R$ 1.200,00 pela conta "Itaú"
  Então o "Itaú" diminui R$ 1.200,00
  E a fatura fica Paga
  E o total de despesas do mês não aumenta

Cenário: Pagamento parcial
  Quando pago R$ 500,00 de uma fatura de R$ 1.200,00
  Então a fatura fica Parcialmente paga com R$ 700,00 em aberto
  E o sistema oferece registrar o saldo como dívida de cartão
```

### FIN-042 — Limite disponível
- **Epic:** EPIC-007 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-039, FIN-041
- **Story:** Como usuário, quero ver o limite disponível do cartão para não ultrapassá-lo.
- **Description:** Disponível = limite − (compras e parcelas não pagas de todas as faturas abertas/futuras). Exibir percentual de utilização (sem depender só de cor).
- **Acceptance Criteria:**
```gherkin
Cenário: Limite após pagamento
  Dado limite de R$ 8.000,00 e notebook de R$ 6.000,00 em 10x
  Quando pago a primeira fatura de R$ 600,00
  Então o limite disponível é R$ 2.600,00
```

### FIN-043 — Antecipar ou cancelar parcelas
- **Epic:** EPIC-007 · **Priority:** P2 · **Release:** V1 · **Dependencies:** FIN-039
- **Story:** Como usuário, quero antecipar ou estornar parcelas para refletir negociações e devoluções.
- **Description:** Antecipação move parcelas futuras para a fatura atual (com desconto opcional informado). Estorno cancela parcelas restantes e gera crédito.
- **Acceptance Criteria:**
```gherkin
Cenário: Antecipação
  Dado 8 parcelas restantes de R$ 600,00
  Quando antecipo 2 parcelas com desconto de R$ 30,00
  Então a fatura atual recebe R$ 1.170,00 e restam 6 parcelas futuras
```

---

## EPIC-008 — Budget

Orçamento mensal por categoria e subcategoria com alertas. Release: **MVP-α** (subcategoria na V1).

### FIN-044 — Definir orçamento mensal por categoria
- **Epic:** EPIC-008 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-034
- **Story:** Como usuário, quero definir quanto posso gastar por categoria no mês para controlar meus gastos.
- **Description:** `Budget` por mês (ano-mês) com `BudgetItem` por categoria; valor ≥ 0. Mostrar renda prevista do mês como referência e o total não alocado.
- **Acceptance Criteria:**
```gherkin
Cenário: Criar orçamento
  Quando defino Alimentação R$ 1.200,00, Transporte R$ 700,00 e Lazer R$ 500,00 para novembro/2026
  Então o orçamento de novembro totaliza R$ 2.400,00
  E "FirstBudgetCreated" é emitido se for o primeiro do workspace
```

### FIN-045 — Planejado × realizado
- **Epic:** EPIC-008 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-044, FIN-025
- **Story:** Como usuário, quero ver planejado, realizado, restante e percentual usado para ajustar meu comportamento.
- **Description:** Realizado = despesas por **competência** (pagas e pendentes, exceto canceladas), incluindo compras no cartão; subcategorias somam na categoria-pai. `BudgetEngine` puro.
- **Acceptance Criteria:**
```gherkin
Cenário: Acompanhamento
  Dado orçamento de Alimentação de R$ 1.200,00
  E despesas de Alimentação de R$ 960,00 em novembro (incluindo cartão)
  Quando abro o orçamento
  Então vejo realizado R$ 960,00, restante R$ 240,00 e 80% utilizado
```

### FIN-046 — Alertas de orçamento 70/80/90/100%
- **Epic:** EPIC-008 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-045, FIN-079
- **Story:** Como usuário, quero ser alertado quando me aproximar do limite para mudar de rumo a tempo.
- **Description:** Evento `BudgetThresholdReached` uma única vez por limiar/categoria/mês; notificação in-app.
- **Acceptance Criteria:**
```gherkin
Cenário: Limiar de 90%
  Dado Alimentação com R$ 1.000,00 realizados de R$ 1.200,00
  Quando registro despesa de R$ 90,00 em Alimentação
  Então recebo uma notificação de 90% para Alimentação
  E não recebo novamente a de 90% no mesmo mês
```

### FIN-047 — Copiar orçamento do mês anterior
- **Epic:** EPIC-008 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-044
- **Story:** Como usuário, quero copiar o orçamento anterior para não redigitar todo mês.
- **Description:** Opção de usar a média realizada dos últimos 3 meses como sugestão.
- **Acceptance Criteria:**
```gherkin
Cenário: Copiar
  Dado orçamento de outubro definido e novembro sem orçamento
  Quando escolho "Copiar de outubro"
  Então novembro recebe os mesmos itens e valores, editáveis
```

### FIN-048 — Orçamento por subcategoria
- **Epic:** EPIC-008 · **Priority:** P2 · **Release:** V1 · **Dependencies:** FIN-045
- **Story:** Como usuário, quero orçar subcategorias (ex.: Delivery) para controlar gastos específicos.
- **Description:** Soma das subcategorias não pode exceder a categoria-pai quando ambas forem orçadas (aviso, não bloqueio).
- **Acceptance Criteria:**
```gherkin
Cenário: Subcategoria
  Quando defino Alimentação R$ 1.200,00 e Delivery R$ 300,00
  Então acompanho Delivery separadamente dentro de Alimentação
```

---

## EPIC-009 — Recurring Transactions

Regras de recorrência (Weekly, Monthly, Quarterly, Yearly, Custom) que alimentam previsões. Release: **MVP-α**.

### FIN-049 — Criar recorrência
- **Epic:** EPIC-009 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-025
- **Story:** Como usuário, quero cadastrar contas fixas (aluguel, internet, Netflix) para que o sistema preveja despesas futuras.
- **Description:** Frequências: semanal, mensal, trimestral, anual, personalizada (a cada N dias/semanas/meses). Data inicial, fim opcional (data ou nº de ocorrências), valor estimado, conta/cartão, categoria. `RecurrenceEngine` gera ocorrências virtuais para projeções.
- **Acceptance Criteria:**
```gherkin
Cenário: Aluguel mensal
  Quando crio "Aluguel" de R$ 1.800,00 todo dia 5 a partir de 05/11/2026
  Então a projeção de fluxo de caixa mostra R$ 1.800,00 em todo dia 5 futuro

Cenário: Dia 31
  Quando crio recorrência mensal no dia 31
  Então em meses sem dia 31 a ocorrência cai no último dia do mês
```

### FIN-050 — Materialização automática de lançamentos
- **Epic:** EPIC-009 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-049, FIN-106
- **Story:** Como usuário, quero que as contas recorrentes apareçam como pendentes antes do vencimento para eu só precisar marcar como pagas.
- **Description:** Job diário idempotente materializa ocorrências que vencem nos próximos 30 dias como transações `Pending` ligadas à regra (chave única `recurring_id + occurrence_date`).
- **Acceptance Criteria:**
```gherkin
Cenário: Idempotência
  Dado a recorrência "Internet" no dia 10
  Quando o job executa duas vezes no mesmo dia
  Então existe apenas uma transação pendente para 10/11/2026
```

### FIN-051 — Editar "somente esta" ou "esta e as seguintes"
- **Epic:** EPIC-009 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-050
- **Story:** Como usuário, quero alterar o valor de uma recorrência a partir de certa data sem mudar o passado.
- **Description:** "Esta e as seguintes" encerra a regra atual e cria nova versão a partir da data; ocorrências pagas nunca são alteradas.
- **Acceptance Criteria:**
```gherkin
Cenário: Reajuste do aluguel
  Dado o aluguel de R$ 1.800,00 com ocorrências pagas até outubro
  Quando altero para R$ 1.950,00 "desta em diante" a partir de dezembro
  Então outubro permanece R$ 1.800,00
  E dezembro em diante passa a R$ 1.950,00 na projeção
```

### FIN-052 — Encerrar ou pausar recorrência
- **Epic:** EPIC-009 · **Priority:** P1 · **Release:** MVP-α · **Dependencies:** FIN-049
- **Story:** Como usuário, quero encerrar uma assinatura cancelada (ex.: academia) para que ela saia das previsões.
- **Acceptance Criteria:**
```gherkin
Cenário: Encerrar
  Quando encerro a recorrência "Academia" em 30/11/2026
  Então pendentes futuras não pagas são canceladas
  E a projeção não inclui mais a academia após essa data
```

---

## EPIC-010 — Debts

Cadastro e acompanhamento de dívidas. Release: **MVP-β**.

### FIN-053 — Cadastrar dívida
- **Epic:** EPIC-010 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-021
- **Story:** Como usuário endividado, quero cadastrar minhas dívidas para enxergar o tamanho real do problema.
- **Description:** Tipos: Cartão, Empréstimo, Financiamento, Cheque especial, Dívida pessoal, Dívida tributária, Outros. Campos: credor, saldo devedor, taxa de juros (fração + periodicidade), CET (opcional), nº de parcelas restantes, valor da parcela, dia de vencimento, valor mínimo, permite antecipação, observações. Valida coerência (ex.: parcela × nº parcelas ≥ saldo quando há juros). Taxa ausente marcada como "desconhecida" (afeta a qualidade das simulações e é exibido ao usuário). Auditado.
- **Acceptance Criteria:**
```gherkin
Cenário: Empréstimo pessoal
  Quando cadastro empréstimo no "Banco X" com saldo R$ 8.000,00, juros 3,5% a.m., 12 parcelas de R$ 827,00
  Então a dívida aparece na lista com custo mensal e previsão de quitação
  E suas parcelas futuras entram na projeção de fluxo de caixa
  E um AuditLog "DebtCreated" é registrado

Cenário: Taxa desconhecida
  Quando cadastro uma dívida sem taxa de juros
  Então ela é salva com aviso de que as simulações usarão premissa explícita
```

### FIN-054 — Registrar pagamento de dívida
- **Epic:** EPIC-010 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-053, FIN-025
- **Story:** Como usuário, quero registrar pagamentos de parcelas e amortizações para ver o saldo devedor diminuir.
- **Description:** `DebtPayment` vinculado a uma transação de saída (categoria "Dívidas"); separa amortização e juros quando informado. Amortização extra atualiza saldo.
- **Acceptance Criteria:**
```gherkin
Cenário: Pagamento de parcela
  Dado uma dívida com saldo de R$ 8.000,00
  Quando registro pagamento de R$ 827,00 sendo R$ 280,00 de juros
  Então o saldo devedor passa a R$ 7.453,00
  E a saída de R$ 827,00 aparece no extrato da conta
```

### FIN-055 — Visão consolidada de dívidas
- **Epic:** EPIC-010 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-053
- **Story:** Como usuário, quero ver total devido, parcelas mensais, juros estimados e atrasos para entender minha situação.
- **Description:** Atraso e dias em atraso **derivados** (C6). Ordenações por taxa, saldo e parcela. Comprometimento da renda com dívidas.
- **Acceptance Criteria:**
```gherkin
Cenário: Comprometimento de renda
  Dado renda mensal prevista de R$ 5.000,00
  E parcelas de dívidas de R$ 700,00 e fatura média de R$ 1.200,00
  Quando abro "Dívidas"
  Então vejo o total devido, o total de parcelas mensais e o comprometimento de 14% da renda com parcelas
```

### FIN-056 — Quitar dívida
- **Epic:** EPIC-010 · **Priority:** P1 · **Release:** MVP-β · **Dependencies:** FIN-054
- **Story:** Como usuário, quero marcar uma dívida como quitada e ver essa conquista para me manter motivado.
- **Description:** Quando saldo = 0, status `PaidOff`, evento `DebtPaidOff`, celebração discreta e registro no histórico.
- **Acceptance Criteria:**
```gherkin
Cenário: Última parcela
  Quando o pagamento zera o saldo devedor
  Então a dívida fica PaidOff com a data de quitação
  E vejo uma mensagem de conquista e o novo total devido
```

---

## EPIC-011 — Debt Planning

Simulação e planos de quitação; núcleo do diferencial. Avalanche × Snowball + aporte extra no **MVP-β** (C2); demais na **V1**. Detalhes em `15-debt-engine.md`.

### FIN-057 — Comparar Avalanche × Snowball
- **Epic:** EPIC-011 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-055
- **Story:** Como usuário endividado, quero comparar estratégias de quitação para escolher a que faz mais sentido para mim.
- **Description:** `DebtEngine` simula mês a mês com orçamento mensal total para dívidas: Avalanche (maior taxa primeiro), Snowball (menor saldo primeiro). Saída: tempo, total pago, juros, data estimada sem dívidas, ordem de quitação, premissas, `EngineVersion`. Linguagem de simulação, sem promessa (C12).
- **Acceptance Criteria:**
```gherkin
Cenário: Fixture do prompt §51
  Dado receita de R$ 8.000,00, despesas de R$ 5.000,00 e R$ 3.000,00 disponíveis
  E dívidas que somam R$ 15.000,00 com taxas diferentes (fixture DEBT-02)
  Quando comparo as estratégias
  Então vejo para cada uma: meses até quitar, total pago, juros e data estimada
  E os valores coincidem com os esperados na fixture documentada
  E vejo a seção "Premissas utilizadas"

Cenário: Orçamento insuficiente
  Dado que o valor mensal para dívidas é menor que a soma dos mínimos
  Quando simulo
  Então vejo o alerta de que o plano não cobre os pagamentos mínimos e o valor faltante
```

### FIN-058 — Simular aporte extra mensal
- **Epic:** EPIC-011 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-057
- **Story:** Como usuário, quero simular "Tenho R$ 500 extras por mês" para ver quanto tempo e juros economizo.
- **Acceptance Criteria:**
```gherkin
Cenário: Extra de R$ 500
  Dado uma simulação base
  Quando informo R$ 500,00 extras por mês
  Então todas as estratégias são recalculadas
  E vejo a economia de juros e de meses em relação à base
```

### FIN-059 — Estratégia de liberação de fluxo (menor parcela)
- **Epic:** EPIC-011 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-057
- **Story:** Como usuário com orçamento apertado, quero priorizar dívidas que liberam mais caixa mensal para respirar mais rápido.
- **Description:** Ordena por razão parcela/saldo (maior liberação de fluxo por real amortizado); mostra mês a mês o caixa liberado.
- **Acceptance Criteria:**
```gherkin
Cenário: Comparação com fluxo liberado
  Quando incluo a estratégia de liberação de fluxo
  Então vejo, além do total de juros, em que mês cada parcela deixa de existir e o fluxo liberado acumulado
```

### FIN-060 — Estratégia personalizada
- **Epic:** EPIC-011 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-057
- **Story:** Como usuário, quero definir a ordem de prioridade das dívidas (ex.: dívida com familiar primeiro) para refletir fatores que o cálculo não conhece.
- **Acceptance Criteria:**
```gherkin
Cenário: Ordem manual
  Quando reordeno as dívidas manualmente e simulo
  Então o resultado segue a ordem escolhida e é comparado às estratégias automáticas
```

### FIN-061 — Simular aporte pontual (bônus)
- **Epic:** EPIC-011 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-057
- **Story:** Como usuário, quero simular "Receberei R$ 5.000 de bônus em dezembro" para ver o impacto no plano.
- **Acceptance Criteria:**
```gherkin
Cenário: Bônus em dezembro
  Quando informo aporte único de R$ 5.000,00 em 12/2026
  Então a simulação aplica o valor em dezembro segundo a estratégia escolhida
  E mostra a nova data estimada de quitação
```

### FIN-062 — Salvar plano de dívidas e acompanhar
- **Epic:** EPIC-011 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-057, FIN-054
- **Story:** Como usuário, quero salvar a estratégia escolhida e acompanhar se estou cumprindo o plano.
- **Description:** `DebtPlan` guarda entradas e `EngineVersion` (reprodutível). Compara planejado × realizado mês a mês e permite recalcular. `FirstDebtPlanCreated`.
- **Acceptance Criteria:**
```gherkin
Cenário: Desvio do plano
  Dado um plano salvo que previa amortizar R$ 1.500,00 em novembro
  E pagamentos reais de R$ 1.000,00
  Quando abro o plano
  Então vejo o desvio de R$ 500,00 e a nova data estimada
```

### FIN-063 — Plano de Recuperação Financeira
- **Epic:** EPIC-011 · **Priority:** P0 (V1) · **Release:** V1 · **Dependencies:** FIN-062, FIN-070, FIN-109
- **Story:** Como usuário em dificuldade, quero um plano em etapas para sair do vermelho e construir reserva.
- **Description:** Etapas: 1 Estabilizar fluxo · 2 Eliminar déficit · 3 Reserva mínima · 4 Eliminar dívidas caras · 5 Demais dívidas · 6 Reserva completa · 7 Construir patrimônio. Cada etapa: objetivo, ações, prazo estimado, progresso, indicadores e premissas. Etapa atual determinada por regras determinísticas documentadas. Sem promessa de resultado.
- **Acceptance Criteria:**
```gherkin
Cenário: Usuário com déficit
  Dado resultado mensal previsto de -R$ 400,00 e dívidas caras
  Quando gero o plano
  Então a etapa atual é "Eliminar déficit mensal"
  E vejo ações baseadas nos meus dados (ex.: categorias não essenciais acima da média)
  E vejo como cada número foi calculado
```

---

## EPIC-012 — Cash Flow

Projeção de saldo futuro com explicação. Release: **MVP-β** (30/60/90 dias); 6/12 meses na **V1**. Detalhes em `16-cashflow-engine.md`.

### FIN-064 — Projeção de saldo 30/60/90 dias
- **Epic:** EPIC-012 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-022, FIN-040, FIN-049, FIN-053
- **Story:** Como usuário, quero ver meu saldo projetado dia a dia para saber o que acontecerá com meu dinheiro.
- **Description:** `CashFlowEngine` considera: saldo atual das contas (não arquivadas, marcadas como "incluir na projeção"), transações pendentes, ocorrências virtuais de recorrências, vencimentos de faturas (não as compras individuais), parcelas de dívidas. Gráfico `SfChart` de saldo diário.
- **Acceptance Criteria:**
```gherkin
Cenário: Projeção simples
  Dado saldo atual de R$ 2.000,00 em 01/11/2026
  E salário de R$ 5.000,00 dia 5, aluguel de R$ 1.800,00 dia 5 e fatura de R$ 1.200,00 dia 10
  Quando abro a projeção de 30 dias
  Então o saldo projetado em 05/11 é R$ 5.200,00 e em 10/11 é R$ 4.000,00
```

### FIN-065 — Detectar déficit futuro e evento causador
- **Epic:** EPIC-012 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-064
- **Story:** Como usuário, quero ser avisado se meu saldo puder ficar negativo e saber o motivo para agir antes.
- **Description:** `FutureCashDeficit`: primeira data com saldo < 0, valor mínimo e eventos do dia que o causaram. Gera insight/notificação.
- **Acceptance Criteria:**
```gherkin
Cenário: Saldo negativo previsto
  Dado que em 18/12/2026 vence uma fatura de R$ 2.300,00 e o saldo projetado anterior é R$ 1.900,00
  Quando abro a projeção
  Então vejo "Seu saldo poderá ficar negativo em 18/12/2026"
  E vejo que o evento causador é a fatura do cartão "Visa Itaú" de R$ 2.300,00
```

### FIN-066 — Explicação da projeção
- **Epic:** EPIC-012 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-064
- **Story:** Como usuário, quero entender como o saldo projetado foi calculado para confiar no número.
- **Acceptance Criteria:**
```gherkin
Cenário: Como chegamos nesse resultado
  Quando clico em "Como chegamos nesse resultado?" para uma data
  Então vejo saldo atual + receitas previstas − contas previstas − faturas − parcelas = saldo projetado
  E cada parcela da soma lista os lançamentos de origem
```

### FIN-067 — Projeção mensal 6 e 12 meses
- **Epic:** EPIC-012 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-064
- **Story:** Como usuário, quero ver o resultado projetado mês a mês para o próximo ano para planejar grandes decisões.
- **Description:** Agregação mensal; inclui contribuições de metas e plano de dívidas salvo; premissa de renda variável (média dos últimos 3 meses) explícita.
- **Acceptance Criteria:**
```gherkin
Cenário: 12 meses
  Quando escolho o horizonte de 12 meses
  Então vejo por mês receitas, despesas, parcelas, resultado e saldo final projetado
```

---

## EPIC-013 — Goals (V1)

### FIN-068 — Criar meta com contribuição necessária
- **Epic:** EPIC-013 · **Priority:** P0 (V1) · **Release:** V1 · **Dependencies:** FIN-021
- **Story:** Como usuário, quero criar uma meta (viagem, carro, casa) e saber quanto guardar por mês para alcançá-la.
- **Description:** Campos: nome, tipo, valor alvo, valor atual, data alvo, contribuição mensal planejada, conta vinculada opcional. Contribuição necessária = (alvo − atual) / meses restantes (sem rendimento no MVP da funcionalidade; rendimento opcional como premissa explícita).
- **Acceptance Criteria:**
```gherkin
Cenário: Viagem
  Dado hoje 01/11/2026
  Quando crio "Viagem" com alvo R$ 6.000,00, atual R$ 1.200,00 e data alvo 01/11/2027
  Então vejo a contribuição necessária de R$ 400,00 por mês
```

### FIN-069 — Registrar contribuições e progresso
- **Epic:** EPIC-013 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-068
- **Story:** Como usuário, quero registrar aportes e ver se estou no ritmo para manter a motivação.
- **Acceptance Criteria:**
```gherkin
Cenário: Meta atrasada
  Dado que os aportes acumulados estão abaixo do ritmo necessário
  Quando abro a meta
  Então vejo que ela está atrasada, quanto falta e a nova contribuição necessária
  E ao atingir o alvo o evento GoalCompleted é emitido
```

---

## EPIC-014 — Financial Health (V1)

### FIN-070 — Indicadores de saúde financeira explicáveis
- **Epic:** EPIC-014 · **Priority:** P0 (V1) · **Release:** V1 · **Dependencies:** FIN-096
- **Story:** Como usuário, quero ver indicadores da minha saúde financeira com explicação e ações para saber onde melhorar.
- **Description:** SavingsRate, DebtToIncome, EssentialExpenseRatio, EmergencyFundCoverage, CreditCardUtilization, CashFlowMargin, DebtServiceRatio, BudgetAdherence. Cada um: valor, faixa, explicação, ações possíveis. Metodologia em `18-financial-health.md`.
- **Acceptance Criteria:**
```gherkin
Cenário: Indicador sem dados suficientes
  Dado que não há 3 meses de histórico
  Quando abro a saúde financeira
  Então indicadores dependentes de histórico mostram "dados insuficientes" em vez de um número
```

### FIN-071 — Histórico de indicadores
- **Epic:** EPIC-014 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-070
- **Story:** Como usuário, quero ver a evolução dos indicadores mês a mês para saber se estou avançando.
- **Description:** `FinancialSnapshot` mensal gerado por job com `EngineVersion`.
- **Acceptance Criteria:**
```gherkin
Cenário: Evolução
  Dado snapshots de 6 meses
  Quando abro um indicador
  Então vejo seu gráfico histórico e a versão da metodologia de cada ponto
```

### FIN-072 — Score consolidado versionado
- **Epic:** EPIC-014 · **Priority:** P2 · **Release:** V1 (fim) ou V2 · **Dependencies:** FIN-071
- **Story:** Como usuário, quero um resumo único da minha saúde financeira cuja fórmula eu possa entender.
- **Description:** Fórmula pública, pesos documentados e versionados (C11). Mudança de versão não reescreve histórico.
- **Acceptance Criteria:**
```gherkin
Cenário: Transparência
  Quando clico no score
  Então vejo cada indicador, seu peso e a versão da fórmula
```

---

## EPIC-015 — Insights (V1/V2)

### FIN-073 — Variação de gastos por categoria
- **Epic:** EPIC-015 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-029
- **Story:** Como usuário, quero ser avisado quando um gasto sobe muito em relação ao meu padrão para corrigir a tempo.
- **Description:** `FinancialInsightEngine`: compara mês atual (proporcional) × média de 6 meses; limiar mínimo de valor e de amostra para evitar ruído. Texto sempre com números reais e período.
- **Acceptance Criteria:**
```gherkin
Cenário: Aumento de delivery
  Dado média de R$ 250,00/mês em Delivery nos últimos 6 meses e R$ 330,00 neste mês
  Quando os insights são gerados
  Então vejo "Seus gastos com Delivery aumentaram 32% em relação à média dos últimos 6 meses"
```

### FIN-074 — Detecção de assinaturas recorrentes
- **Epic:** EPIC-015 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-073, FIN-100
- **Story:** Como usuário, quero descobrir assinaturas que esqueci para cortar desperdícios.
- **Acceptance Criteria:**
```gherkin
Cenário: Assinaturas
  Dado 7 cobranças com mesmo comerciante normalizado e valor semelhante mensal
  Quando os insights são gerados
  Então vejo "Você possui 7 assinaturas recorrentes" com a lista e o total mensal
```

### FIN-075 — Insights avançados
- **Epic:** EPIC-015 · **Priority:** P2 · **Release:** V2 · **Dependencies:** FIN-073
- **Story:** Como usuário, quero insights sobre padrões (fim de semana, fatura × renda, gastos acima da média) para entender meu comportamento.
- **Acceptance Criteria:**
```gherkin
Cenário: Fatura sobre renda
  Dado fatura de R$ 2.100,00 e renda de R$ 5.000,00
  Então vejo "Sua fatura representa 42% da renda" com link para o detalhe
```

---

## EPIC-016 — Reports (V1/V2)

### FIN-076 — Relatórios essenciais
- **Epic:** EPIC-016 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-029
- **Story:** Como usuário, quero relatórios de receitas × despesas, despesas por categoria e fluxo mensal para entender para onde vai meu dinheiro.
- **Description:** Filtros: período, conta, categoria, membro, tag. `SfChart`/`SfAccumulationChart` com tabela acessível equivalente.
- **Acceptance Criteria:**
```gherkin
Cenário: Despesas por categoria
  Quando abro o relatório de outubro
  Então vejo o gráfico e a tabela com valores e percentuais que somam 100%
```

### FIN-077 — Relatórios avançados
- **Epic:** EPIC-016 · **Priority:** P2 · **Release:** V1 · **Dependencies:** FIN-076, FIN-110
- **Story:** Como usuário, quero relatórios de evolução de gastos, patrimônio, dívidas, cartões, orçamento e metas para acompanhar meu progresso.
- **Acceptance Criteria:**
```gherkin
Cenário: Evolução de 12 meses
  Quando seleciono "Evolução de gastos" de 12 meses
  Então vejo a série mensal por categoria
```

### FIN-078 — Exportação CSV/Excel/PDF
- **Epic:** EPIC-016 · **Priority:** P2 · **Release:** V2 · **Dependencies:** FIN-076
- **Story:** Como usuário, quero exportar relatórios para compartilhar com contador ou família.
- **Acceptance Criteria:**
```gherkin
Cenário: Exportação respeita permissão
  Dado que sou Viewer
  Quando exporto o relatório
  Então o arquivo contém apenas dados do workspace atual e a exportação é auditada
```

---

## EPIC-017 — Notifications

### FIN-079 — Central de notificações in-app
- **Epic:** EPIC-017 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-106
- **Story:** Como usuário, quero uma central de notificações para ver alertas importantes em um só lugar.
- **Description:** Notificação por usuário e workspace; lida/não lida; geradas a partir do outbox. MVP: orçamento; MVP-β: déficit futuro, contas vencendo, assinatura.
- **Acceptance Criteria:**
```gherkin
Cenário: Contador de não lidas
  Dado 3 notificações não lidas
  Quando abro a central e leio uma
  Então o contador mostra 2
```

### FIN-080 — Preferências de notificação
- **Epic:** EPIC-017 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-079
- **Story:** Como usuário, quero escolher quais alertas recebo e por qual canal para não ser incomodado.
- **Description:** `NotificationPreference` por tipo × canal. E-mails transacionais de segurança e cobrança não podem ser desativados.
- **Acceptance Criteria:**
```gherkin
Cenário: Desativar e-mail de orçamento
  Quando desativo e-mails de orçamento
  Então continuo recebendo o alerta in-app, mas não o e-mail
```

### FIN-081 — Alertas por e-mail de vencimentos e saldo negativo
- **Epic:** EPIC-017 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-080, FIN-065
- **Story:** Como usuário, quero receber e-mail de contas vencendo, fatura fechando e saldo futuro negativo para agir mesmo sem abrir o app.
- **Acceptance Criteria:**
```gherkin
Cenário: Conta vencendo amanhã
  Dado uma despesa pendente vencendo amanhã e e-mail habilitado
  Quando o job diário executa
  Então recebo um único e-mail sem valores financeiros detalhados no assunto
```

---

## EPIC-018 — Open Finance (V2)

Via provedor autorizado no ecossistema Open Finance Brasil; sem scraping e sem credenciais bancárias. Requisitos regulatórios: **NEEDS VALIDATION** (`19-open-finance.md`).

### FIN-082 — Conectar instituição com consentimento
- **Epic:** EPIC-018 · **Priority:** P0 (V2) · **Release:** V2 · **Dependencies:** FIN-097
- **Story:** Como usuário, quero conectar meu banco com consentimento para não digitar transações.
- **Acceptance Criteria:**
```gherkin
Cenário: Consentimento concedido
  Quando autorizo o compartilhamento no ambiente da instituição
  Então o consentimento é registrado com escopo, validade e data
  E nenhuma credencial bancária é armazenada pelo sistema
```

### FIN-083 — Sincronização assíncrona
- **Epic:** EPIC-018 · **Priority:** P0 (V2) · **Release:** V2 · **Dependencies:** FIN-082, FIN-099
- **Story:** Como usuário, quero que contas, transações e cartões sejam sincronizados automaticamente e sem duplicidade.
- **Acceptance Criteria:**
```gherkin
Cenário: Sem duplicidade
  Dado transações já importadas por OFX
  Quando a sincronização traz as mesmas transações
  Então elas são reconciliadas e não duplicadas
```

### FIN-084 — Revogar consentimento
- **Epic:** EPIC-018 · **Priority:** P0 (V2) · **Release:** V2 · **Dependencies:** FIN-082
- **Story:** Como usuário, quero revogar o acesso ao meu banco a qualquer momento.
- **Acceptance Criteria:**
```gherkin
Cenário: Revogação
  Quando revogo o consentimento
  Então a sincronização para imediatamente, a revogação é propagada ao provedor e auditada
  E os dados já importados permanecem, salvo se eu pedir exclusão
```

---

## EPIC-019 — AI Assistant (V2)

### FIN-085 — Perguntas em linguagem natural
- **Epic:** EPIC-019 · **Priority:** P1 · **Release:** V2 · **Dependencies:** FIN-070, FIN-073, FIN-062
- **Story:** Como usuário, quero perguntar "Quanto gastei com alimentação?" e receber resposta baseada nos meus dados.
- **Description:** `IFinancialAssistant` usa ferramentas que chamam queries/engines determinísticos; o LLM apenas redige. Resposta cita a fonte (período, filtros). Feature flag `AI`.
- **Acceptance Criteria:**
```gherkin
Cenário: Número vem do engine
  Quando pergunto "Quanto gastei com alimentação em outubro?"
  Então o valor exibido é idêntico ao do relatório de outubro
  E a resposta mostra o período e o filtro usados

Cenário: Sem dados
  Quando pergunto algo sem dados disponíveis
  Então o assistente diz que não há dados suficientes, sem estimar números
```

### FIN-086 — Explicação do diagnóstico por IA
- **Epic:** EPIC-019 · **Priority:** P2 · **Release:** V2 · **Dependencies:** FIN-085
- **Story:** Como usuário, quero uma explicação em linguagem simples do meu diagnóstico e plano.
- **Acceptance Criteria:**
```gherkin
Cenário: Narrativa fiel
  Quando peço a explicação
  Então todos os números do texto existem no resultado estruturado do engine
```

---

## EPIC-020 — Administration

Painel do SaaS em `/admin` com least privilege: sem acesso a dados financeiros por padrão. Release: **MVP-β**.

### FIN-087 — Painel admin de usuários, workspaces e assinaturas
- **Epic:** EPIC-020 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-005, FIN-016
- **Story:** Como administrador da plataforma, quero consultar usuários, workspaces e assinaturas para dar suporte sem ver as finanças dos clientes.
- **Description:** Papel `PlatformAdmin` (e `PlatformSupport` somente leitura), 2FA obrigatório. Exibe metadados (status, datas, contagens), nunca transações/valores. Acesso auditado.
- **Acceptance Criteria:**
```gherkin
Cenário: Sem dados financeiros
  Dado que sou PlatformAdmin
  Quando abro um workspace no painel
  Então vejo status da assinatura, membros e datas
  E não vejo contas, transações ou valores
  E um AuditLog "AdminViewedWorkspace" é registrado

Cenário: 2FA obrigatório
  Dado que sou PlatformAdmin sem 2FA
  Quando acesso /admin
  Então sou obrigado a configurar 2FA antes de continuar
```

### FIN-088 — Monitor e reprocessamento de webhooks
- **Epic:** EPIC-020 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-016
- **Story:** Como administrador, quero ver webhooks e pagamentos com falha e reprocessá-los para corrigir inconsistências.
- **Acceptance Criteria:**
```gherkin
Cenário: Reprocessar
  Dado um evento com falha de processamento
  Quando aciono "Reprocessar"
  Então ele é processado de forma idempotente e o resultado é auditado
```

### FIN-089 — Feature flags
- **Epic:** EPIC-020 · **Priority:** P1 · **Release:** MVP-β · **Dependencies:** FIN-102
- **Story:** Como administrador, quero ligar recursos por ambiente e por workspace para lançar com segurança.
- **Description:** `Microsoft.FeatureManagement` com flags `OpenFinance`, `AI`, `DebtPlannerV2`, `FamilySharing`, `InvestmentModule`; filtro por workspace (provider próprio).
- **Acceptance Criteria:**
```gherkin
Cenário: Flag por workspace
  Quando habilito "DebtPlannerV2" para um workspace de teste
  Então apenas esse workspace vê o recurso
```

### FIN-090 — Métricas de produto e negócio
- **Epic:** EPIC-020 · **Priority:** P1 · **Release:** MVP-β · **Dependencies:** FIN-016
- **Story:** Como gestor do SaaS, quero ver trials, conversão, MRR, churn e falhas de pagamento para acompanhar o negócio.
- **Description:** Eventos de produto sem dados financeiros detalhados do cliente (apenas marcos).
- **Acceptance Criteria:**
```gherkin
Cenário: MRR
  Dado 100 assinaturas Active a R$ 19,90
  Então o MRR exibido é R$ 1.990,00
```

---

## EPIC-021 — Privacy/LGPD

### FIN-091 — Termos, política e registro de consentimentos
- **Epic:** EPIC-021 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-102
- **Story:** Como titular, quero saber como meus dados são usados e ter meus aceites registrados.
- **Description:** `ConsentRecord` com tipo, versão do documento, data, IP e user agent. Nova versão exige novo aceite. Textos: **NEEDS LEGAL VALIDATION**.
- **Acceptance Criteria:**
```gherkin
Cenário: Nova versão da política
  Dado que aceitei a versão 1 da Política de Privacidade
  Quando a versão 2 é publicada
  Então no próximo acesso preciso ler e aceitar a versão 2
```

### FIN-092 — Exportar meus dados
- **Epic:** EPIC-021 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-106
- **Story:** Como titular, quero exportar meus dados em formato legível por máquina.
- **Description:** Job gera arquivo (JSON + CSV) com dados pessoais e dos workspaces em que sou Owner (para workspaces de terceiros, apenas dados que criei — NEEDS LEGAL VALIDATION). Link temporário, reautenticação exigida, auditado.
- **Acceptance Criteria:**
```gherkin
Cenário: Exportação
  Quando solicito "Exportar meus dados" e confirmo minha senha
  Então recebo um e-mail com link válido por 24 horas para baixar o arquivo
```

### FIN-093 — Excluir minha conta
- **Epic:** EPIC-021 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-018, FIN-013
- **Story:** Como titular, quero excluir minha conta e meus dados.
- **Description:** Reautenticação; cancela assinatura; período de carência (proposta 30 dias) antes da eliminação/anonimização definitiva; registros de cobrança e auditoria retidos pelo prazo legal (NEEDS LEGAL VALIDATION). Owner de workspace familiar com membros deve transferir a propriedade ou excluir o workspace.
- **Acceptance Criteria:**
```gherkin
Cenário: Owner com membros
  Dado que sou Owner de um workspace com outros membros
  Quando solicito a exclusão da conta
  Então sou orientado a transferir a propriedade ou excluir o workspace antes

Cenário: Exclusão confirmada
  Quando confirmo a exclusão
  Então a assinatura é cancelada, perco acesso imediatamente
  E após a carência meus dados pessoais e financeiros são eliminados ou anonimizados
```

---

## EPIC-022 — Onboarding & Diagnóstico

Onboarding guiado e diagnóstico financeiro inicial v0 (C3). Release: **MVP-β** (checklist no MVP-α).

### FIN-094 — Wizard de perfil financeiro
- **Epic:** EPIC-022 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-021, FIN-037, FIN-049, FIN-053
- **Story:** Como novo usuário, quero responder perguntas guiadas sobre minha vida financeira para não começar em um dashboard vazio.
- **Description:** Etapas puláveis e retomáveis: renda (valor, tipo fixa/variável/mista, dia de recebimento, outras fontes), dependentes, contas, cartões, financiamentos/empréstimos/dívidas/cheque especial/parcelamentos, reserva, investimentos, objetivos. Respostas criam registros reais (contas, recorrências de renda, dívidas) — não um questionário isolado.
- **Acceptance Criteria:**
```gherkin
Cenário: Renda cria recorrência
  Quando informo renda fixa de R$ 5.000,00 recebida todo dia 5
  Então é criada a recorrência de receita "Salário" de R$ 5.000,00 no dia 5

Cenário: Retomar depois
  Dado que parei o wizard na etapa de cartões
  Quando volto ao app
  Então retomo da etapa de cartões
```

### FIN-095 — Checklist de primeiro acesso
- **Epic:** EPIC-022 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-008
- **Story:** Como novo usuário, quero ver meu progresso de configuração para saber o próximo passo.
- **Description:** Itens: conta criada, perfil financeiro, adicionar conta, adicionar cartão, registrar renda, registrar despesas, informar dívidas, receber diagnóstico. Estados vazios com orientação em todas as telas.
- **Acceptance Criteria:**
```gherkin
Cenário: Progresso
  Dado que criei conta e uma conta bancária
  Quando abro o dashboard
  Então o checklist mostra esses itens concluídos e destaca "Adicionar cartão"
```

### FIN-096 — Diagnóstico financeiro inicial v0
- **Epic:** EPIC-022 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-094, FIN-064, FIN-055
- **Story:** Como novo usuário, quero receber um diagnóstico da minha situação para saber por onde começar.
- **Description:** 4 indicadores sem score: margem de fluxo, comprometimento da renda com dívidas, uso do limite de cartões, cobertura da reserva. Faixas e textos explicativos, primeiras ações sugeridas, premissas. Evento `OnboardingCompleted`.
- **Acceptance Criteria:**
```gherkin
Cenário: Fixture fluxo comprometido (prompt §51)
  Dado renda de R$ 5.000,00, despesas essenciais de R$ 3.000,00, cartão de R$ 1.200,00 e empréstimo de R$ 700,00
  Quando o diagnóstico é gerado
  Então a margem de fluxo é R$ 100,00 (2% da renda)
  E a situação é classificada como "fluxo comprometido"
  E vejo a explicação do cálculo e as próximas ações sugeridas
```

---

## EPIC-023 — Imports

Importação OFX/CSV com revisão e categorização automática (C4). Release: **MVP-β** (Excel na V1).

### FIN-097 — Importar OFX com pré-visualização
- **Epic:** EPIC-023 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-025
- **Story:** Como usuário, quero importar o extrato OFX do meu banco para não digitar transações.
- **Description:** Fluxo: upload → leitura → preview → categorização → detecção de duplicados → confirmação → importação. Limite de tamanho, validação de conteúdo. Nada é gravado antes da confirmação. Lote de importação auditado e reversível.
- **Acceptance Criteria:**
```gherkin
Cenário: Importação com revisão
  Quando envio um OFX com 40 transações para a conta "Itaú"
  Então vejo o preview com categoria sugerida e marcação de possíveis duplicados
  E nada é gravado até eu confirmar
  E após confirmar, as transações são criadas em um lote que posso desfazer
```

### FIN-098 — Importar CSV com mapeamento de colunas
- **Epic:** EPIC-023 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-097
- **Story:** Como usuário, quero importar CSV mapeando colunas para usar extratos de qualquer banco.
- **Description:** Detecção de delimitador, encoding, formato de data e decimal brasileiro; mapeamento salvo por "modelo" para reutilizar.
- **Acceptance Criteria:**
```gherkin
Cenário: Formato brasileiro
  Dado um CSV com ";" e valores "1.234,56"
  Quando mapeio data, descrição e valor
  Então o valor é interpretado como 1234,56
```

### FIN-099 — Detecção de duplicados
- **Epic:** EPIC-023 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-097
- **Story:** Como usuário, quero que o sistema identifique lançamentos repetidos para não contar duas vezes.
- **Description:** Chave forte (FITID do OFX) e chave heurística (conta + data ± 2 dias + valor + descrição normalizada). Heurística nunca descarta sozinha: marca para revisão.
- **Acceptance Criteria:**
```gherkin
Cenário: Reimportar o mesmo arquivo
  Quando importo o mesmo OFX duas vezes
  Então na segunda vez todas as transações aparecem como duplicadas e desmarcadas por padrão
```

### FIN-100 — Categorização automática por regras e aprendizado com correções
- **Epic:** EPIC-023 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-097, FIN-035
- **Story:** Como usuário, quero que "UBER" vá para Transporte e "IFOOD" para Alimentação automaticamente e que minhas correções virem regras.
- **Description:** `TransactionCategorizationEngine`: normalização de comerciante, regras do workspace (prioridade), histórico do workspace, regras globais padrão. Correção oferece "Criar regra para próximas". Arquitetura preparada para ML.
- **Acceptance Criteria:**
```gherkin
Cenário: Correção gera regra
  Dado que "PADARIA SAO JOSE" foi sugerida como "Outros"
  Quando corrijo para "Alimentação" e marco "Criar regra"
  Então as próximas importações com esse comerciante são sugeridas como "Alimentação"
```

### FIN-101 — Importar Excel
- **Epic:** EPIC-023 · **Priority:** P2 · **Release:** V1 · **Dependencies:** FIN-098
- **Story:** Como usuário, quero importar planilhas Excel que já uso para migrar meu histórico.
- **Acceptance Criteria:**
```gherkin
Cenário: XLSX
  Quando envio um .xlsx e escolho a aba
  Então sigo o mesmo fluxo de mapeamento do CSV
```

---

## EPIC-024 — Platform/Foundation

Capacidades técnicas transversais. Release: **F0** a **MVP-β**.

### FIN-102 — Solução, build e CI
- **Epic:** EPIC-024 · **Priority:** P0 · **Release:** F0 · **Dependencies:** —
- **Story:** Como desenvolvedor, quero a solução estruturada com build e testes automatizados para evoluir com segurança.
- **Acceptance Criteria:**
```gherkin
Cenário: Pipeline
  Quando abro um pull request
  Então o CI executa restore, build, testes unitários, de integração e de arquitetura
  E falha se qualquer regra de arquitetura for violada
```

### FIN-103 — Isolamento de tenant na infraestrutura
- **Epic:** EPIC-024 · **Priority:** P0 · **Release:** F0/MVP-α · **Dependencies:** FIN-102
- **Story:** Como plataforma, quero garantir que nenhuma consulta retorne dados de outro workspace.
- **Description:** `ITenantContext`, global query filters, interceptor de gravação, FKs compostas, teste de arquitetura contra `IgnoreQueryFilters`, suíte base de testes de isolamento.
- **Acceptance Criteria:**
```gherkin
Cenário: Acesso cruzado
  Dado workspaces A e B com contas
  Quando um usuário de A consulta a conta de B pelo Id
  Então recebe NotFound

Cenário: Gravação cruzada
  Quando o código tenta salvar entidade com WorkspaceId diferente do contexto
  Então a gravação é rejeitada
```

### FIN-104 — Observabilidade base
- **Epic:** EPIC-024 · **Priority:** P0 · **Release:** F0 · **Dependencies:** FIN-102
- **Story:** Como operador, quero logs estruturados, CorrelationId, métricas e health checks para diagnosticar problemas.
- **Acceptance Criteria:**
```gherkin
Cenário: Sem dados sensíveis
  Quando ocorre um login ou erro de pagamento
  Então o log contém CorrelationId e não contém senha, token, CVV ou número de cartão
```

### FIN-105 — Auditoria
- **Epic:** EPIC-024 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-103
- **Story:** Como plataforma, quero registrar operações críticas em `AuditLog` imutável para rastreabilidade.
- **Acceptance Criteria:**
```gherkin
Cenário: Registro
  Quando um membro é removido
  Então o AuditLog contém ator, workspace, ação, alvo, data, IP e CorrelationId, sem dados sensíveis
```

### FIN-106 — Jobs em background e outbox
- **Epic:** EPIC-024 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-102
- **Story:** Como plataforma, quero jobs confiáveis e eventos publicados via outbox para recorrências, notificações, e-mails e webhooks.
- **Acceptance Criteria:**
```gherkin
Cenário: Consistência
  Quando uma transação é salva e gera evento de domínio
  Então o evento é gravado no outbox na mesma transação de banco
  E é processado ao menos uma vez com handlers idempotentes
```

---

## EPIC-025 — Simulações "Posso comprar?" (V1)

### FIN-107 — Simular impacto de uma compra
- **Epic:** EPIC-025 · **Priority:** P0 (V1) · **Release:** V1 · **Dependencies:** FIN-067, FIN-045, FIN-062
- **Story:** Como usuário, quero simular uma compra antes de fazê-la para entender as consequências.
- **Description:** Entrada: produto, valor, forma (à vista, parcelado no cartão, nº de parcelas, data). Saída: impacto no orçamento da categoria, no fluxo projetado (menor saldo, déficit), comprometimento de renda, atraso em metas e no plano de dívidas. **Não** responde sim/não; apresenta cenários.
- **Acceptance Criteria:**
```gherkin
Cenário: Notebook 10x R$ 500
  Quando simulo "Notebook" de R$ 5.000,00 em 10x de R$ 500,00
  Então vejo o comprometimento adicional de renda, o menor saldo projetado e se surge déficit
  E vejo quantos meses o plano de dívidas e as metas atrasam
  E nenhum dado real é alterado
```

### FIN-108 — Comparar cenários de compra
- **Epic:** EPIC-025 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-107
- **Story:** Como usuário, quero comparar à vista, parcelado e adiado para escolher a melhor forma.
- **Acceptance Criteria:**
```gherkin
Cenário: Três cenários
  Quando comparo à vista hoje, 10x hoje e à vista daqui a 4 meses
  Então vejo lado a lado o impacto de cada cenário nos mesmos indicadores
```

---

## EPIC-026 — Patrimônio & Reserva (V1)

### FIN-109 — Reserva de emergência
- **Epic:** EPIC-026 · **Priority:** P0 (V1) · **Release:** V1 · **Dependencies:** FIN-045, FIN-068
- **Story:** Como usuário, quero saber de quanto precisa ser minha reserva e acompanhar o progresso.
- **Description:** Alvo = média das despesas essenciais dos últimos 3–6 meses × meses escolhidos (3, 6, 9, 12). Contas marcadas como reserva compõem o valor atual. Cria meta especial.
- **Acceptance Criteria:**
```gherkin
Cenário: Reserva de 6 meses
  Dado despesas essenciais médias de R$ 3.000,00
  E R$ 4.500,00 em contas marcadas como reserva
  Quando escolho 6 meses
  Então o alvo é R$ 18.000,00 e o progresso é 25%
```

### FIN-110 — Ativos, passivos e patrimônio líquido
- **Epic:** EPIC-026 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-022, FIN-055
- **Story:** Como usuário, quero registrar bens e ver meu patrimônio líquido.
- **Description:** Ativos: contas (automático), investimentos, imóveis, veículos, outros (valor manual com data). Passivos: dívidas (automático) e faturas em aberto (C8), sem dupla contagem. NetWorth = Assets − Liabilities.
- **Acceptance Criteria:**
```gherkin
Cenário: Patrimônio
  Dado contas com R$ 10.000,00, carro avaliado em R$ 40.000,00 e dívidas de R$ 15.000,00
  Então o patrimônio líquido é R$ 35.000,00
```

### FIN-111 — Evolução patrimonial
- **Epic:** EPIC-026 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-110, FIN-071
- **Story:** Como usuário, quero ver a evolução do patrimônio mês a mês para saber se estou avançando.
- **Acceptance Criteria:**
```gherkin
Cenário: Série histórica
  Dado snapshots mensais de 12 meses
  Então vejo o gráfico de ativos, passivos e patrimônio líquido
```

---

## EPIC-027 — Dashboard

Painel principal com progressive disclosure: "o que preciso saber?" → "por quê?" → "o que posso fazer?". Release: **MVP-α** (projeção e diagnóstico entram no MVP-β; modo recuperação na V1).

### FIN-112 — Dashboard principal
- **Epic:** EPIC-027 · **Priority:** P0 · **Release:** MVP-α · **Dependencies:** FIN-022, FIN-040, FIN-045, FIN-095
- **Story:** Como usuário, quero ver em uma tela saldo, mês, próximas contas, faturas e orçamento para saber como estou.
- **Description:** Saudação, saldo consolidado, receitas/despesas/resultado do mês, próximas contas (7 dias), faturas, orçamento resumido, checklist de onboarding enquanto incompleto. Estados vazios orientados. `SfSkeleton` no carregamento.
- **Acceptance Criteria:**
```gherkin
Cenário: Dashboard vazio
  Dado um workspace sem transações
  Quando abro o dashboard
  Então vejo o checklist e chamadas para cadastrar conta e transações, nunca uma tela vazia

Cenário: Desempenho
  Dado 5.000 transações no workspace
  Então o dashboard carrega em menos de 1,5 segundo no p95
```

### FIN-113 — Previsão de fechamento do mês
- **Epic:** EPIC-027 · **Priority:** P0 · **Release:** MVP-β · **Dependencies:** FIN-064
- **Story:** Como usuário, quero ver como meu mês deve terminar para corrigir o rumo antes.
- **Acceptance Criteria:**
```gherkin
Cenário: Resultado previsto
  Dado receitas realizadas e previstas de R$ 5.000,00 e despesas realizadas e previstas de R$ 5.300,00 no mês
  Então o dashboard mostra resultado previsto de -R$ 300,00 com acesso à explicação
```

### FIN-114 — Modo recuperação no dashboard
- **Epic:** EPIC-027 · **Priority:** P1 · **Release:** V1 · **Dependencies:** FIN-063
- **Story:** Como usuário endividado, quero que o dashboard destaque meu plano de recuperação para focar no que importa.
- **Description:** Ativado por regra determinística (ex.: déficit previsto, dívida em atraso ou comprometimento acima da faixa crítica). Pode ser desativado pelo usuário.
- **Acceptance Criteria:**
```gherkin
Cenário: Usuário em recuperação
  Dado que tenho dívidas em atraso
  Quando abro o dashboard
  Então o primeiro bloco é o Plano de Recuperação com a etapa atual e a próxima ação
```

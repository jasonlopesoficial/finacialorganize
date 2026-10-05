# 06 — Regras de Negócio

> Fonte de verdade das regras funcionais. Identificadores `BR-<ÁREA>-###` são estáveis: nunca reutilizar um número removido.
> Convenções gerais (dinheiro, datas, arredondamento) estão em `CLAUDE.md §5` e são pressupostas aqui.
> Regras marcadas **NEEDS VALIDATION** dependem de confirmação externa (emissor, gateway, jurídico, contábil).
> Em caso de divergência sobre assinatura/cobrança, prevalece `13-subscription-billing.md`; sobre cálculos detalhados de engines, prevalecem `14..18-*.md`.

## Sumário de áreas

| Área | Escopo |
|---|---|
| GEN | Regras gerais (dinheiro, datas, tempo) |
| WS | Workspace |
| MEM | Membros, papéis e permissões |
| FAM | Família avançada: rateio, acertos e visão por membro (V2) |
| INV | Convites |
| SUB | Assinatura (resumo) |
| ACC | Contas financeiras e saldo |
| TXN | Transações, status, competência, split, transferência |
| CAT | Categorias e tags |
| CARD | Cartões de crédito e limite |
| BILL | Faturas de cartão |
| INST | Parcelamentos |
| REC | Recorrências |
| BUD | Orçamento |
| DEBT | Dívidas |
| GOAL | Metas |
| RES | Reserva de emergência |
| NW | Patrimônio líquido |
| CF | Fluxo de caixa projetado |
| HLT | Saúde financeira (resumo) |
| IMP | Importação e categorização |
| NOTIF | Notificações |
| DEL | Exclusão e soft delete |
| LGPD | Privacidade (resumo) |

> Observação: o prefixo de convites é `INV`; o de faturas é `BILL` (para evitar colisão com "invoice").

---

## GEN — Regras gerais

| ID | Regra |
|---|---|
| BR-GEN-001 | Todo valor monetário é `decimal` com precisão `numeric(19,4)` e moeda explícita. Valores são persistidos **positivos**; o efeito (entrada/saída) é dado pelo tipo da transação. |
| BR-GEN-002 | Moeda do workspace é definida na criação (padrão `BRL`) e **não pode ser alterada** no MVP. Toda entidade financeira do workspace usa a mesma moeda. |
| BR-GEN-003 | Cálculos intermediários usam precisão total. Arredondamento para 2 casas ocorre apenas ao **materializar** valores (parcelas, totais de fatura, exibição), com `MidpointRounding.AwayFromZero`. |
| BR-GEN-004 | "Hoje" é a data corrente no fuso do workspace (padrão `America/Sao_Paulo`), obtida via `TimeProvider`. |
| BR-GEN-005 | Datas financeiras (vencimento, pagamento, competência) são `DateOnly`. Instantes técnicos (criação, alteração, eventos) são `DateTimeOffset` UTC. |
| BR-GEN-006 | Quando um dia configurado (fechamento, vencimento, dia de recorrência) não existir no mês (ex.: 31 em fevereiro), usa-se o **último dia do mês**. |
| BR-GEN-007 | Ajustes por fim de semana/feriado **não** são aplicados automaticamente no MVP. Recorrências podem optar por "dia útil anterior/seguinte" na V1 (calendário de feriados nacionais: **NEEDS VALIDATION** de fonte). |
| BR-GEN-008 | Nenhum número exibido como insight, diagnóstico ou projeção pode ser produzido por LLM; todos vêm de engines determinísticos (ver `14-financial-engine.md`). |

## WS — Workspace

| ID | Regra |
|---|---|
| BR-WS-001 | Ao concluir o cadastro, o usuário cria um workspace do tipo `Individual` ou `Family` e torna-se seu `Owner`. |
| BR-WS-002 | Todo dado financeiro pertence a exatamente um workspace (`WorkspaceId`), nunca ao usuário. |
| BR-WS-003 | Um workspace tem exatamente **um** `Owner` ativo. |
| BR-WS-004 | Um usuário pode pertencer a vários workspaces; no MVP, um usuário pode ser `Owner` de no máximo **1 workspace Individual e 1 Family** (limite revisável; cada workspace exige assinatura própria — ver D2 em `ANALYSIS.md`). |
| BR-WS-005 | Workspace `Individual` possui apenas o Owner. Para convidar pessoas, o Owner converte o workspace para `Family` (conversão Individual → Family permitida a qualquer momento; Family → Individual só com um único membro ativo). |
| BR-WS-006 | Nome do workspace: 2 a 60 caracteres, sem unicidade global. |
| BR-WS-007 | Fuso horário, idioma e moeda são definidos na criação; fuso e idioma podem ser alterados pelo Owner/Admin. Alterar o fuso não reprocessa datas `DateOnly` já registradas. |
| BR-WS-008 | O workspace só aceita gravações financeiras se a assinatura estiver em estado que permita escrita (ver BR-SUB-003). Leitura e exportação permanecem conforme BR-SUB-004. |
| BR-WS-009 | Exclusão de workspace: somente o Owner, com reautenticação. Entra em `PendingDeletion` por **30 dias** (cancelável), depois os dados financeiros são eliminados definitivamente (ver BR-DEL e `12-lgpd.md`). A assinatura é cancelada imediatamente ao solicitar. **Implementado (2026-10-05):** confirmação com a senha e o nome do espaço; durante a carência só se consulta a assinatura e o dono cancela a exclusão (`Workspace.PendingDeletion` para o resto); excluir/cancelar fica liberado mesmo sem assinatura ativa; job diário `workspace-purge` elimina os dados (inclusive anexos) e deixa "Espaço excluído". |

## MEM — Membros, papéis e permissões

| ID | Regra |
|---|---|
| BR-MEM-001 | Papéis: `Owner`, `Admin`, `Member`, `Viewer`. Papel "familiar" (cônjuge, adulto, dependente) é um **rótulo de relacionamento** (`Relationship`) independente do papel de permissão. |
| BR-MEM-002 | Workspace `Family` admite até **6 membros ativos** incluindo o Owner (proposta D10; configurável por plano). Convites pendentes contam no limite. |
| BR-MEM-003 | Dependente menor de idade é cadastrado como **membro sem login** (`UserId = null`), usado apenas para atribuição de responsabilidade. Login somente para maiores de 18 anos. **NEEDS LEGAL VALIDATION** (LGPD art. 14). |
| BR-MEM-004 | Cada membro com login usa suas próprias credenciais. Compartilhamento de senha é proibido e não há "login como" outro membro. |
| BR-MEM-005 | O Owner não pode sair nem ser removido; para sair, transfere a propriedade para um membro `Admin` com login, maior de idade e e-mail verificado, que precisa aceitar a transferência. |
| BR-MEM-006 | Apenas Owner altera papel de Admin; Owner e Admin alteram papéis de Member/Viewer. Ninguém altera o próprio papel. |
| BR-MEM-007 | Remover um membro revoga o acesso imediatamente (invalidação de sessão/circuito para aquele workspace). Os registros criados por ele permanecem, preservando `CreatedByUserId`. |
| BR-MEM-008 | `Member` pode editar/excluir apenas transações que criou **ou** das quais é responsável; Admin/Owner editam qualquer uma. |

### Matriz de permissões (MVP)

Legenda: ✓ permitido · ◐ restrito (ver nota) · ✗ negado.

| Ação | Owner | Admin | Member | Viewer |
|---|:-:|:-:|:-:|:-:|
| Ver dashboard, relatórios, projeções | ✓ | ✓ | ✓ | ✓ |
| Criar/editar transações | ✓ | ✓ | ◐ (BR-MEM-008) | ✗ |
| Excluir transações | ✓ | ✓ | ◐ (BR-MEM-008) | ✗ |
| Criar/editar contas e cartões | ✓ | ✓ | ✗ | ✗ |
| Arquivar/excluir contas e cartões | ✓ | ✓ | ✗ | ✗ |
| Gerenciar categorias, tags, regras de categorização | ✓ | ✓ | ◐ (só tags) | ✗ |
| Gerenciar orçamento | ✓ | ✓ | ✗ | ✗ |
| Gerenciar recorrências | ✓ | ✓ | ◐ (as que criou) | ✗ |
| Gerenciar dívidas e planos de quitação | ✓ | ✓ | ✗ | ✗ |
| Executar simulações ("Posso comprar?", estratégias) sem salvar | ✓ | ✓ | ✓ | ✓ |
| Gerenciar metas e contribuições | ✓ | ✓ | ◐ (só contribuições) | ✗ |
| Importar arquivos | ✓ | ✓ | ✓ | ✗ |
| Conexões Open Finance (V2) | ✓ | ✓ | ✗ | ✗ |
| Convidar/remover Member e Viewer | ✓ | ✓ | ✗ | ✗ |
| Convidar/remover/promover Admin | ✓ | ✗ | ✗ | ✗ |
| Assinatura e meio de pagamento | ✓ | ✗ | ✗ | ✗ |
| Configurações do workspace (nome, fuso) | ✓ | ✓ | ✗ | ✗ |
| Exportar dados do workspace | ✓ | ✓ | ✗ | ✗ |
| Ver log de auditoria do workspace | ✓ | ✓ | ✗ | ✗ |
| Transferir propriedade / excluir workspace | ✓ | ✗ | ✗ | ✗ |
| Dividir despesa entre membros (V2, flag `FamilySharing`) | ✓ | ✓ | ◐ (BR-MEM-008) | ✗ |
| Registrar/excluir acerto entre membros (V2) | ✓ | ✓ | ◐ (BR-FAM-005) | ✗ |

As permissões são implementadas como **policies nomeadas** (`Workspace.Transactions.Write` etc.) mapeadas para papéis, nunca como checagem de string de papel espalhada pelo código.

## FAM — Família avançada (V2, T-303)

| ID | Regra |
|---|---|
| BR-FAM-001 | Disponível só em workspace `Family` com a flag `FamilySharing` ligada (globalmente ou para o workspace). Fora disso, os casos de uso devolvem `Family.Disabled`. |
| BR-FAM-002 | Rateio: uma **despesa** (não parcela de compra parcelada, não lançamento automático) é dividida entre 2 e 6 membros ativos distintos; as partes, positivas com 2 casas, somam exatamente o valor (a mensagem mostra a diferença). Quem pagou é o **responsável** pelo lançamento e precisa estar definido; pode não ter parte (pagou só pelos outros). Em "partes iguais", a diferença de centavos vai para a primeira parte (quem registra aparece primeiro). A divisão pode ser feita no próprio formulário do lançamento ou depois, em "Mais ações". |
| BR-FAM-003 | Mudar o valor da despesa ou remover o responsável desfaz o rateio; trocar o responsável mantém as partes (muda quem pagou). |
| BR-FAM-004 | Saldo entre membros (motor `FamilyBalanceEngine`, puro): cada rateio credita a quem pagou as partes dos outros e debita de cada um a própria parte; acertos reduzem a dívida de quem pagou. Sugestões casam o maior devedor com o maior credor até zerar (no máximo membros − 1 transferências). Considera todos os meses. |
| BR-FAM-005 | Acerto é só um registro do pagamento feito entre pessoas fora do sistema: **não** é receita, despesa nem transferência entre contas. Owner/Admin registram e excluem qualquer acerto; Member só os de que participa (ou que registrou); Viewer só consulta. Data não pode ser futura. |
| BR-FAM-006 | Visão por membro no mês, por competência, sem transferências, pagamentos de fatura nem ajustes automáticos: "Pagou" = despesas de que é responsável; "Gasto dele(a)" = despesas não rateadas de que é responsável + as partes dele nos rateios. Lançamentos sem responsável aparecem à parte. |

## INV — Convites

| ID | Regra |
|---|---|
| BR-INV-001 | Convites são enviados por e-mail pelo Owner/Admin, com papel pretendido (`Admin` só pelo Owner; `Owner` nunca é convidável). |
| BR-INV-002 | O token tem 256 bits aleatórios (CSPRNG), é enviado apenas no link e armazenado como **hash SHA-256**. |
| BR-INV-003 | Validade: **7 dias**. Uso **único**: após aceito, recusado, revogado ou expirado, o token é inválido. |
| BR-INV-004 | Reenviar um convite gera novo token e invalida o anterior. |
| BR-INV-005 | O aceite exige usuário autenticado com **e-mail verificado igual** (case-insensitive, normalizado) ao e-mail convidado. Se não houver conta, o link conduz ao cadastro com e-mail pré-preenchido e bloqueado. |
| BR-INV-006 | Não é possível convidar e-mail já membro ativo, nem manter dois convites pendentes para o mesmo e-mail no mesmo workspace. |
| BR-INV-007 | Limite anti-abuso: 20 convites por workspace a cada 24 h. |
| BR-INV-008 | Convidado que aceita **não** inicia trial nem assinatura própria: o acesso decorre da assinatura do workspace. |
| BR-INV-009 | Convite, aceite, recusa, revogação e expiração geram `AuditLog`. |

## SUB — Assinatura (resumo; detalhes em `13-subscription-billing.md`)

| ID | Regra |
|---|---|
| BR-SUB-001 | A assinatura pertence ao **Workspace**; o pagador é o Owner. |
| BR-SUB-002 | O estado da assinatura (`Trialing`, `Active`, `PastDue`, `Suspended`, `Canceled`, `Expired`) é alterado **somente pelo backend**, a partir de webhooks do gateway, jobs de reconciliação ou ações explícitas do Owner. |
| BR-SUB-003 | Escrita de dados financeiros permitida em `Trialing`, `Active` e `PastDue` (período de tolerância). |
| BR-SUB-004 | Em `Suspended`, `Canceled` (após fim do período pago) e `Expired`: acesso **somente leitura + exportação**; nenhum dado é apagado por inadimplência antes do prazo de retenção definido em `12-lgpd.md`. |
| BR-SUB-005 | Um trial por pessoa: o mesmo usuário (e, se o gateway permitir identificar, o mesmo cartão/fingerprint) não inicia um segundo trial. **NEEDS VALIDATION** de disponibilidade de fingerprint no gateway. |
| BR-SUB-006 | Nenhum dado de cartão além de token, bandeira, últimos 4 dígitos e validade é persistido. |

## ACC — Contas financeiras e saldo

| ID | Regra |
|---|---|
| BR-ACC-001 | Tipos: `Checking` (conta corrente), `Savings` (poupança), `Wallet` (carteira), `Digital` (conta digital), `Investment` (conta investimento), `Cash` (dinheiro), `Other`. |
| BR-ACC-002 | Nome obrigatório (1–60), único entre contas não excluídas do workspace (case-insensitive). |
| BR-ACC-003 | Saldo inicial (`InitialBalance`, pode ser negativo, ex.: cheque especial) vale **no início** de `InitialBalanceDate` (padrão: data de criação da conta). |
| BR-ACC-004 | **Saldo atual** = `InitialBalance` + Σ efeitos de transações **pagas** (`Status = Paid`), não excluídas, com data de pagamento ≥ `InitialBalanceDate` e ≤ hoje. Efeitos: receita (+), despesa (−), transferência saída (−), transferência entrada (+), pagamento de fatura (−), estorno em conta (+). |
| BR-ACC-005 | Transações pagas com data anterior a `InitialBalanceDate` são consideradas **já refletidas** no saldo inicial: aparecem em relatórios, mas não alteram o saldo. A UI informa isso ao registrar. |
| BR-ACC-006 | **Saldo previsto** em uma data D = saldo atual + Σ efeitos de transações `Pending` com data ≤ D + ocorrências projetadas (recorrências virtuais e parcelas) até D. |
| BR-ACC-007 | Ajuste de saldo: quando o usuário informa o saldo real, o sistema cria uma transação na categoria de sistema "Ajuste de saldo" (entrada ou saída) pela diferença. Essa categoria é **excluída** de relatórios de receitas/despesas e de indicadores. |
| BR-ACC-008 | `IncludeInTotal` (padrão verdadeiro; falso para `Investment`) define se a conta compõe o **saldo consolidado disponível** do dashboard e do fluxo de caixa. Toda conta compõe o patrimônio. |
| BR-ACC-009 | Conta com transações não pode ser excluída; só **arquivada** (`Archived`). Conta arquivada não recebe novas transações nem aparece em seletores, mas mantém histórico e saldo no patrimônio enquanto o saldo for diferente de zero (aviso ao arquivar com saldo). |
| BR-ACC-010 | Conta sem transações pode ser excluída (soft delete). |

## TXN — Transações

| ID | Regra |
|---|---|
| BR-TXN-001 | Tipos: `Income` (receita), `Expense` (despesa), `Transfer` (perna de transferência), `CardPayment` (pagamento de fatura), `Refund` (estorno). |
| BR-TXN-002 | Campos obrigatórios: descrição (1–200), valor > 0, data, tipo, status; categoria obrigatória para `Income`/`Expense`/`Refund` (exceto quando houver split). |
| BR-TXN-003 | Origem do dinheiro: `Income` e `Refund` em conta exigem `AccountId`; `Expense` exige **exatamente um** entre `AccountId` e `CreditCardId`; `Refund` em cartão exige `CreditCardId`; `Transfer` exige `AccountId` + `TransferGroupId`; `CardPayment` exige `AccountId` + `CreditCardId` + `CreditCardInvoiceId`. |
| BR-TXN-004 | Status persistidos: `Pending`, `Paid`, `Canceled`. **`Overdue` é derivado**: `Pending` e `Date < hoje`. Nunca é gravado. |
| BR-TXN-005 | Transações em cartão de crédito não têm status de pagamento individual: são `Paid` por definição no momento da compra (o compromisso de caixa é a fatura). O atraso é avaliado na **fatura** (BR-BILL-007). |
| BR-TXN-006 | `Date` é a data de vencimento (se `Pending`) ou de pagamento/ocorrência (se `Paid`). Ao marcar como paga, a data de pagamento pode diferir do vencimento; o vencimento original é preservado em `DueDate`. |
| BR-TXN-007 | `CompetenceDate` (competência) padrão = `Date`; pode ser alterada (ex.: salário de setembro recebido em 5/10). Relatórios de gastos, orçamento e indicadores mensais usam **competência**; saldo e fluxo de caixa usam **data de caixa**. |
| BR-TXN-008 | Para compras no cartão, a competência padrão de cada lançamento (inclusive parcelas) é o **mês de referência da fatura** em que ele cai (BR-INST-005). A data da compra é mantida em `Date`. |
| BR-TXN-009 | **Transferência** gera duas transações (`Transfer`) com o mesmo `TransferGroupId`: saída na conta de origem e entrada na de destino, mesmo valor, mesma data e mesmo status. Origem ≠ destino. Editar/excluir uma perna afeta as duas, atomicamente. Transferências não são receita nem despesa. |
| BR-TXN-010 | Transferência para conta `Investment` é movimentação (não despesa). Para registrar aporte em investimento **não** acompanhado como conta, usa-se despesa na categoria "Investimentos" (classe `SavingsInvestment`), que é excluída do cálculo de despesas de consumo nos indicadores. |
| BR-TXN-011 | **Split** (divisão): uma despesa/receita pode ser dividida em 2 a 20 partes, cada uma com categoria e valor > 0; Σ partes = valor total (validação exata em 4 casas). Com split, a categoria da transação fica nula e relatórios/orçamento usam as partes. Remover o split exige escolher uma categoria única. |
| BR-TXN-012 | Tags: até 10 por transação. |
| BR-TXN-013 | Anexos: até 5 por transação, 10 MB cada, tipos permitidos `pdf, jpg, jpeg, png, webp, heic`; validação por assinatura de arquivo (magic bytes), não só extensão. Armazenados em object storage, nunca no banco. |
| BR-TXN-014 | `CreatedByUserId` = quem registrou (imutável, auditoria). `ResponsibleMemberId` = membro a quem a movimentação pertence (opcional; padrão = membro de quem criou). Relatórios por membro usam `ResponsibleMemberId`. `UpdatedByUserId` registra a última alteração. |
| BR-TXN-015 | Transação cancelada (`Canceled`) permanece no histórico, sem efeito em saldo, orçamento, projeções ou relatórios. |
| BR-TXN-016 | Alterar valor, data, conta ou status de transação `Paid` gera `AuditLog` com valores anterior e novo. |
| BR-TXN-017 | `Refund` (estorno) pode referenciar a transação original (`RefundOfTransactionId`); em relatórios, reduz a despesa da categoria da original (ou da própria categoria, se sem referência). Estorno não pode exceder o valor da original. |
| BR-TXN-018 | Transações geradas por recorrência ou parcelamento mantêm vínculo (`RecurringTransactionId` + `OccurrenceDate` / `InstallmentPlanId` + `InstallmentNumber`). |
| BR-TXN-019 | Origem (`Source`): `Manual`, `Recurring`, `Installment`, `Import`, `OpenFinance`, `System`. Transações de `Import`/`OpenFinance` guardam `ExternalId` para deduplicação. |

## CAT — Categorias e tags

| ID | Regra |
|---|---|
| BR-CAT-001 | Categorias têm `Kind` (`Income` ou `Expense`) e no máximo **2 níveis** (categoria → subcategoria). |
| BR-CAT-002 | Categorias de despesa têm `ExpenseClass`: `Essential`, `Discretionary`, `DebtService`, `SavingsInvestment`, `Other`. A classe é usada por reserva de emergência, indicadores e plano de recuperação. Subcategoria pode sobrescrever a classe da categoria-mãe. |
| BR-CAT-003 | Cada workspace recebe o conjunto padrão de categorias (`09-database-design.md §9`) na criação; o usuário pode renomear, alterar ícone/cor/classe, arquivar e criar novas. |
| BR-CAT-004 | Categorias de sistema (`IsSystem`: "Ajuste de saldo", "Transferência", "Pagamento de fatura") não podem ser editadas, arquivadas nem usadas manualmente. |
| BR-CAT-005 | Nome único por (workspace, categoria-mãe, kind), case-insensitive, entre não arquivadas. |
| BR-CAT-006 | Categoria em uso não pode ser excluída: pode ser **arquivada** ou **mesclada** em outra do mesmo `Kind` (reatribuindo transações, splits, itens de orçamento e regras, com `AuditLog`). |
| BR-CAT-007 | `Kind` de uma categoria em uso não pode ser alterado. |
| BR-CAT-008 | Tags: nome único por workspace (case-insensitive, 1–30 caracteres). Excluir tag remove o vínculo das transações. |

## CARD — Cartões de crédito

| ID | Regra |
|---|---|
| BR-CARD-001 | Campos: nome, bandeira (`Visa`, `Mastercard`, `Elo`, `Amex`, `Hipercard`, `Other`), limite (≥ 0), dia de fechamento (1–31), dia de vencimento (1–31), conta de pagamento padrão (opcional), últimos 4 dígitos (opcional, só identificação visual). |
| BR-CARD-002 | Nunca armazenar número completo, CVV ou validade do cartão do usuário final. |
| BR-CARD-003 | **Limite utilizado** = Σ lançamentos de débito no cartão (despesas, inclusive **todas as parcelas futuras ainda não faturadas**) − Σ estornos − Σ pagamentos de fatura, considerando apenas transações não canceladas e não excluídas. |
| BR-CARD-004 | **Limite disponível** = limite − limite utilizado. Pode ficar negativo (exibido como "acima do limite"), nunca bloqueia o registro. |
| BR-CARD-005 | Alterar dia de fechamento/vencimento afeta apenas faturas **ainda não fechadas**; faturas fechadas mantêm período e vencimento originais. Lançamentos futuros são realocados conforme novo ciclo, com prévia antes de confirmar. |
| BR-CARD-006 | Cartão com lançamentos só pode ser arquivado; arquivar exige faturas quitadas ou confirmação explícita de que o saldo continua contando como passivo. |
| BR-CARD-007 | Cartões adicionais (de membros da família) são cadastrados como cartões distintos ou como o mesmo cartão com `ResponsibleMemberId` nos lançamentos (decisão de UX; limite compartilhado não é modelado no MVP). |

## BILL — Faturas de cartão

| ID | Regra |
|---|---|
| BR-BILL-001 | **Data de fechamento do mês M**: `C(M) = min(ClosingDay, último dia de M)` (BR-GEN-006). |
| BR-BILL-002 | **Atribuição de compra**: uma compra com data `d` pertence à fatura que fecha em `C(M)`, onde M é o menor mês tal que `d < C(M)`. Ou seja, **compra no dia do fechamento vai para a fatura seguinte** (comportamento padrão "melhor dia de compra"). Configurável por cartão (`ClosingDayPurchaseGoesToNextInvoice`, padrão verdadeiro) porque emissores diferem. **NEEDS VALIDATION** por emissor. |
| BR-BILL-003 | Período da fatura de M: `[C(M−1), C(M))` — de forma inclusiva no fechamento anterior, exclusiva no atual (com a configuração padrão). |
| BR-BILL-004 | **Vencimento**: se `DueDay > ClosingDay`, vencimento no mesmo mês do fechamento; caso contrário, no mês seguinte. Dia ajustado por BR-GEN-006. Sem ajuste automático para dia útil (BR-GEN-007). |
| BR-BILL-005 | **Mês de referência** da fatura = mês do vencimento. Exemplo: fechamento dia 28, vencimento dia 5 → fatura que fecha em 28/10 vence em 05/11 e é a "fatura de novembro". |
| BR-BILL-006 | Exemplos obrigatórios de teste. (a) Fechamento 31, vencimento 10: `C(abril) = 30/04`; compra em 29/04 → fatura que fecha em 30/04 e vence em 10/05; compra em 30/04 (dia do fechamento efetivo) → fatura que fecha em 31/05 e vence em 10/06. (b) Fechamento 29, ano bissexto: `C(fev/2028) = 29/02`; compra em 28/02/2028 → fecha 29/02; compra em 29/02/2028 → fecha 29/03/2028. (c) Fechamento 30 em ano não bissexto: `C(fev/2027) = 28/02`; compra em 28/02/2027 → fatura que fecha em 30/03/2027. |
| BR-BILL-007 | Estados da fatura: `Open` (antes do fechamento), `Closed` (fechada, não paga), `PartiallyPaid`, `Paid`. **`Overdue` é derivado**: não `Paid` e vencimento < hoje. |
| BR-BILL-008 | **Total da fatura** = saldo anterior transportado + Σ débitos atribuídos − Σ estornos atribuídos. Pagamentos não reduzem o total; reduzem o **saldo a pagar** (`total − pagamentos`). |
| BR-BILL-009 | **Pagamento de fatura** é uma transação `CardPayment` (saída da conta escolhida) vinculada à fatura; não é despesa (evita dupla contagem — a despesa já foi reconhecida na compra). |
| BR-BILL-010 | Pagamento **total** (≥ saldo a pagar) → `Paid`. Excedente vira crédito no cartão (reduz limite utilizado e é transportado como saldo negativo para a próxima fatura). |
| BR-BILL-011 | Pagamento **parcial** → `PartiallyPaid`. Ao fechar a próxima fatura, o saldo não pago é transportado como "saldo anterior". Juros/IOF do rotativo **não** são calculados automaticamente (taxas desconhecidas): o usuário os registra como despesa no cartão, categoria "Dívidas > Juros e encargos". |
| BR-BILL-012 | Quando há saldo transportado por 2 faturas consecutivas, o sistema gera insight sugerindo registrar o saldo como **dívida de cartão** (rotativo/parcelamento de fatura) para entrar no motor de dívidas. Regras regulatórias do rotativo (limite de permanência e teto de juros) são citadas apenas como informação educacional: **NEEDS VALIDATION** (Res. CMN 4.549/2017 e Lei 14.690/2023). |
| BR-BILL-013 | Faturas são criadas sob demanda (ao atribuir o primeiro lançamento) e garantidas por job até 12 meses à frente quando houver parcelas futuras. Unicidade por (cartão, mês de referência). |
| BR-BILL-014 | Faturas futuras são projetadas no fluxo de caixa na data de vencimento pelo saldo a pagar previsto. |

## INST — Parcelamentos

| ID | Regra |
|---|---|
| BR-INST-001 | Uma compra parcelada cria um `InstallmentPlan` e **N transações** (uma por parcela), N entre 2 e 72 (cartão: 2–24 por padrão; configurável). |
| BR-INST-002 | **Valor da parcela**: `base = truncar(total / N, 2 casas)`; parcelas 2..N = `base`; **parcela 1 = total − base × (N − 1)** (o resto de centavos vai para a primeira). |
| BR-INST-003 | Exemplo: Notebook, R$ 6.000,00 em 10x → 10 parcelas de R$ 600,00. Exemplo com resto: R$ 1.000,00 em 3x → R$ 333,34 + R$ 333,33 + R$ 333,33. R$ 100,00 em 3x → 33,34 + 33,33 + 33,33. |
| BR-INST-004 | Parcelamento com juros: o usuário informa preço à vista e/ou valor da parcela; total financiado = parcela × N (com BR-INST-002 aplicado ao total informado). O custo implícito (total financiado − preço à vista) é exibido e pode alimentar o simulador. |
| BR-INST-005 | **No cartão**: a parcela k cai na fatura `F₁ + (k − 1) meses`, onde F₁ é a fatura da data da compra (BR-BILL-002). Competência de cada parcela = mês de referência da sua fatura. `Date` de todas = data da compra; descrição exibida "Descrição (k/N)". |
| BR-INST-006 | **Em conta** (carnê/boleto): parcela k vence em `PrimeiroVencimento + (k − 1) meses` (BR-GEN-006), status `Pending` até ser paga. |
| BR-INST-007 | Exemplo de projeção (compra 15/10, fechamento 28, vencimento 5): parcelas em faturas de nov, dez, jan, …, ago → R$ 600 em cada mês de referência. Todas compõem o limite utilizado desde a compra (BR-CARD-003) e o fluxo de caixa no vencimento de cada fatura. |
| BR-INST-008 | Editar um plano altera apenas parcelas **não faturadas** (cartão) ou **não pagas** (conta); parcelas passadas permanecem. |
| BR-INST-009 | Cancelar a compra cancela as parcelas futuras; parcelas já faturadas exigem estorno (`Refund`). |
| BR-INST-010 | Antecipação de parcelas no cartão (V1): move parcelas escolhidas para a fatura atual, com desconto informado pelo usuário (registrado como estorno parcial). |

## REC — Recorrências

| ID | Regra |
|---|---|
| BR-REC-001 | Uma `RecurringTransaction` define modelo (tipo, valor, categoria, conta/cartão, descrição) + `RecurrenceRule` (frequência `Weekly`, `Monthly`, `Quarterly`, `Yearly`, `Custom`; intervalo ≥ 1; dia âncora; início; fim opcional por data ou número de ocorrências). |
| BR-REC-002 | `Custom` = a cada N dias, semanas ou meses. `Quarterly` = mensal com intervalo 3. Dia 29–31 em meses curtos segue BR-GEN-006. |
| BR-REC-003 | **Materialização em janela**: ocorrências viram transações `Pending` reais até o **fim do mês seguinte** ao corrente (horizonte de materialização). Ocorrências além disso são **virtuais**: calculadas sob demanda para projeções, nunca gravadas. |
| BR-REC-004 | Materialização é idempotente: unicidade (`RecurringTransactionId`, `OccurrenceDate`). Job diário avança a janela; criar/editar a regra materializa imediatamente. |
| BR-REC-005 | Valor variável (ex.: energia): a regra guarda valor **estimado** (`IsEstimatedAmount`); ao pagar, o usuário confirma o valor real. Projeções usam a estimativa ou, a partir da V1, a média das últimas 3 ocorrências pagas. |
| BR-REC-006 | Edição — **"somente esta"**: altera a transação materializada (materializando antes, se virtual) e a marca como exceção (`IsRecurrenceException`); a regra não muda. |
| BR-REC-007 | Edição — **"esta e as seguintes"**: encerra a regra atual na véspera da ocorrência escolhida e cria nova regra a partir dela; ocorrências `Pending` materializadas a partir dessa data e não marcadas como exceção são removidas e rematerializadas pela nova regra. |
| BR-REC-008 | Edição — **"todas"**: altera a regra e rematerializa todas as ocorrências `Pending` não-exceção; ocorrências `Paid` e `Canceled` **nunca** são alteradas retroativamente. |
| BR-REC-009 | Pular uma ocorrência = materializar como `Canceled`. Pausar a regra interrompe materialização e projeção até ser retomada (sem gerar ocorrências retroativas). |
| BR-REC-010 | Excluir a regra: remove ocorrências `Pending` futuras não-exceção; mantém as pagas. |
| BR-REC-011 | Sistema detecta possíveis recorrências não cadastradas (mesma descrição normalizada e valor semelhante ±10% em 3 meses consecutivos) e **sugere** cadastrar (V1) — nunca cria sem confirmação. |

## BUD — Orçamento

| ID | Regra |
|---|---|
| BR-BUD-001 | Orçamento é **mensal** (um por workspace e mês), composto por itens por categoria ou subcategoria de despesa com valor planejado > 0. |
| BR-BUD-002 | **Realizado** de um item = Σ despesas (e partes de split) não canceladas, `Paid` ou `Pending`, com **competência** no mês, na categoria do item (incluindo suas subcategorias) − estornos correspondentes. |
| BR-BUD-003 | Restante = planejado − realizado (pode ser negativo). Percentual utilizado = realizado / planejado. |
| BR-BUD-004 | Se houver item para a categoria e para subcategorias, os itens de subcategoria são **sublimites** dentro do da categoria; o realizado da categoria inclui todas as subcategorias. A UI alerta quando Σ sublimites > limite da categoria, sem bloquear. |
| BR-BUD-005 | Total do orçamento = Σ itens de nível categoria + itens de subcategorias cuja categoria-mãe não tem item. |
| BR-BUD-006 | **Alertas** em 70%, 80%, 90% e 100% do planejado por item: cada limiar notifica **uma vez** por item/mês; se um lançamento cruza vários limiares, notifica apenas o maior. Reduzir o realizado não "rearma" alertas no mesmo mês. |
| BR-BUD-007 | Criar orçamento: em branco, copiando o mês anterior, ou sugerido pela média de competência dos últimos 3 meses completos (arredondada para cima a múltiplos de R$ 10). |
| BR-BUD-008 | Categorias de sistema e da classe `SavingsInvestment` não entram em orçamento de gastos no MVP. |
| BR-BUD-009 | **Fora do MVP**: rollover (sobra/estouro transportado), orçamento base zero estilo envelopes, orçamento de receitas. |

## DEBT — Dívidas

| ID | Regra |
|---|---|
| BR-DEBT-001 | Tipos: `CreditCard` (rotativo/parcelamento de fatura), `PersonalLoan`, `PayrollLoan` (consignado), `VehicleFinancing`, `RealEstateFinancing`, `Overdraft` (cheque especial), `Personal` (familiares/amigos), `Tax`, `Other`. |
| BR-DEBT-002 | Campos obrigatórios: credor, tipo, saldo devedor atual (> 0) e data de referência do saldo. Opcionais: taxa de juros (com periodicidade mensal/anual), CET, sistema de amortização (`Price`, `SAC`, `Unknown`), parcelas totais/restantes, valor da parcela, dia de vencimento, pagamento mínimo, permite antecipação, observações. |
| BR-DEBT-003 | Taxas são frações (`0.0299` = 2,99%) com periodicidade explícita. Conversão mensal↔anual por juros compostos: `(1 + i_a) = (1 + i_m)^12`. |
| BR-DEBT-004 | Dívida **sem taxa informada** pode ser cadastrada, mas é marcada "dados incompletos": entra em Snowball, fica no fim da ordem em Avalanche e o simulador usa premissa explícita escolhida pelo usuário (nunca uma taxa inventada silenciosamente). |
| BR-DEBT-005 | **Atraso é derivado**: `IsDelinquent` = existe vencimento < hoje sem pagamento correspondente; `DaysDelinquent` = hoje − vencimento mais antigo não pago. Override manual permitido (ex.: dívida já negativada sem parcelas), registrado em auditoria. |
| BR-DEBT-006 | Pagamento de dívida (`DebtPayment`) pode ser vinculado a uma transação de despesa (categoria classe `DebtService`). Se juros/principal forem informados, o saldo reduz pelo principal; senão, reduz pelo valor pago e o saldo fica marcado "estimado", sugerindo atualização pelo extrato. |
| BR-DEBT-007 | Atualização manual do saldo cria registro em histórico de saldo (`DebtBalanceHistory`) e `AuditLog`. |
| BR-DEBT-008 | Dívida com saldo ≤ R$ 0,01 é marcada `PaidOff` (evento `DebtPaidOff`). |
| BR-DEBT-009 | Para evitar dupla contagem: dívida de financiamento **não** gera recorrência automática; o usuário pode vincular uma recorrência existente à dívida (`LinkedRecurringTransactionId`), e o fluxo de caixa projeta apenas uma vez. |
| BR-DEBT-010 | Simulações de quitação (Avalanche, Snowball, liberação de fluxo, personalizada) são calculadas pelo `DebtEngine` (ver `15-debt-engine.md`), sempre exibindo premissas e o aviso de que são estimativas, não promessas. |
| BR-DEBT-011 | Apenas um `DebtPlan` **ativo** por workspace; os demais ficam como cenários salvos. O plano ativo guarda `EngineVersion` e hash dos inputs para reprodutibilidade. |

## GOAL — Metas

| ID | Regra |
|---|---|
| BR-GOAL-001 | Meta: nome, tipo (`EmergencyFund`, `Travel`, `Vehicle`, `Home`, `Education`, `Wedding`, `Retirement`, `Other`), valor alvo > 0, data alvo opcional, valor inicial ≥ 0, contribuição mensal planejada opcional. |
| BR-GOAL-002 | Valor atual = valor inicial + Σ aportes − Σ resgates (`GoalContribution`). Não pode ficar negativo. |
| BR-GOAL-003 | **Contribuição mensal necessária** = `(alvo − atual) / n`, onde `n` = número de meses entre o mês corrente (exclusive) e o mês da data alvo (inclusive), mínimo 1. Sem premissa de rendimento no MVP (opção de taxa de rendimento informada pelo usuário na V1, sempre explícita). |
| BR-GOAL-004 | **Previsão de conclusão** com a contribuição planejada = mês corrente + `ceil((alvo − atual) / contribuição)` meses. Se posterior à data alvo → meta "em risco". Data alvo vencida sem atingir → "atrasada". |
| BR-GOAL-005 | Progresso = atual / alvo, limitado a 100%. Atingir o alvo → `Achieved` (evento `GoalCompleted`), permanece visível. |
| BR-GOAL-006 | Aportes podem ser vinculados a uma transferência para conta de reserva/investimento, mas a meta **não** altera saldos por si só (é um acompanhamento). Uma conta pode ser vinculada à meta para que o valor atual siga o saldo da conta (alternativa a aportes manuais). |

## RES — Reserva de emergência

| ID | Regra |
|---|---|
| BR-RES-001 | **Despesa essencial mensal (DEM)** = média mensal, por competência, das despesas das classes `Essential` e `DebtService` (parcelas mínimas de dívidas continuam devidas numa emergência) nos **últimos 6 meses completos** (N = 6). |
| BR-RES-002 | Histórico insuficiente: com 3 a 5 meses completos, usa-se a média dos meses disponíveis; com **menos de 3 meses**, usa-se o **maior** entre (a) média dos meses disponíveis, (b) despesas essenciais declaradas no onboarding, (c) Σ dos itens de orçamento de categorias essenciais. O resultado é marcado "estimativa preliminar" na UI. |
| BR-RES-003 | O usuário pode substituir a DEM por valor manual (registrado e exibido como "informado pelo usuário"). |
| BR-RES-004 | Objetivo em meses: 3, 6, 9 ou 12. Sugestão **educacional** (não recomendação): renda fixa → 6; renda variável ou mista → 9; o usuário decide. |
| BR-RES-005 | Alvo = DEM × meses. Valor acumulado = Σ saldos das contas marcadas como reserva + valor atual da meta `EmergencyFund` (sem dupla contagem quando a meta está vinculada a conta). Cobertura (meses) = acumulado / DEM. |
| BR-RES-006 | A reserva é representada como uma `Goal` do tipo `EmergencyFund` (no máximo uma ativa por workspace), cujo alvo é recalculado mensalmente; mudanças do alvo ficam em histórico. |

## NW — Patrimônio líquido

| ID | Regra |
|---|---|
| BR-NW-001 | **Ativos** = Σ saldos atuais de todas as contas (inclusive `Investment` e arquivadas com saldo) + Σ valores atuais de ativos manuais (`Asset`: investimentos não acompanhados como conta, imóveis, veículos, outros). Contas com saldo negativo entram como passivo, não como ativo negativo. |
| BR-NW-002 | **Passivos** = Σ saldos devedores das dívidas ativas + limite utilizado dos cartões (BR-CARD-003) **excluindo** parcelas futuras de compras já representadas por uma dívida vinculada + |saldo negativo de contas| + Σ passivos manuais (`Liability`). |
| BR-NW-003 | `NetWorth = Assets − Liabilities`. |
| BR-NW-004 | Ativo manual vinculado a uma conta não pode existir (evita dupla contagem): a conta já é ativo. |
| BR-NW-005 | Valor de ativos manuais é atualizado pelo usuário, com histórico de avaliações (`AssetValuation`). Sem cotação automática no MVP. |
| BR-NW-006 | `FinancialSnapshot` mensal é gravado no último dia do mês (fuso do workspace) por job, para evolução histórica; snapshots são imutáveis e recalculáveis a partir dos dados (registrando `EngineVersion`). |

## CF — Fluxo de caixa projetado (resumo; detalhes em `16-cashflow-engine.md`)

| ID | Regra |
|---|---|
| BR-CF-001 | Horizontes: 30, 60, 90 dias, 6 e 12 meses. Granularidade diária até 90 dias; mensal acima disso. |
| BR-CF-002 | Saldo inicial = Σ saldos atuais das contas com `IncludeInTotal`. |
| BR-CF-003 | Eventos considerados: transações `Pending` (inclusive vencidas, projetadas para hoje), ocorrências virtuais de recorrências, parcelas em conta, faturas (saldo a pagar no vencimento, incluindo parcelas futuras), parcelas de dívidas não vinculadas a recorrência, contribuições planejadas a metas (opcional, ligado por padrão). |
| BR-CF-004 | No mesmo dia, **saídas são aplicadas antes das entradas** (premissa conservadora, explicitada na UI). |
| BR-CF-005 | `FutureCashDeficit`: primeiro dia em que o saldo projetado de fim de dia fica < 0. O resultado informa a data, o valor mínimo e o(s) evento(s) que provocam a virada. |
| BR-CF-006 | Toda projeção exibe a decomposição: saldo atual + receitas previstas − contas previstas − faturas − parcelas = saldo projetado. |

## HLT — Saúde financeira (resumo; metodologia em `18-financial-health.md`)

| ID | Regra |
|---|---|
| BR-HLT-001 | Cada indicador tem valor, classificação, explicação, histórico e ações possíveis. Sem dados suficientes, o indicador é "indisponível" — nunca estimado com números inventados. |
| BR-HLT-002 | Score consolidado (se existir) tem fórmula publicada e `MethodologyVersion`; mudança de fórmula cria nova versão sem recalcular silenciosamente o histórico. |
| BR-HLT-003 | Diagnóstico v0 (MVP): margem de fluxo, comprometimento com dívidas, uso de cartão, cobertura de reserva. |

## IMP — Importação e categorização

| ID | Regra |
|---|---|
| BR-IMP-001 | Formatos: OFX, CSV, XLSX. Tamanho máximo 5 MB, até 5.000 linhas por arquivo. |
| BR-IMP-002 | Fluxo obrigatório: upload → leitura → prévia → mapeamento de colunas (CSV/XLSX) → categorização sugerida → detecção de duplicados → **revisão** → confirmação → importação. |
| BR-IMP-003 | Nada é importado sem confirmação do usuário. Linhas ambíguas (data/valor não interpretados, sinal indefinido, possível duplicado) exigem decisão explícita. |
| BR-IMP-004 | **Duplicado provável**: mesma conta/cartão, mesmo valor, data ±2 dias e descrição normalizada semelhante; ou mesmo `FITID` (OFX) / `ExternalId`. Duplicados ficam desmarcados por padrão. |
| BR-IMP-005 | Arquivo idêntico (mesmo SHA-256) já importado na mesma conta gera aviso antes de prosseguir. |
| BR-IMP-006 | Importação confirmada é atômica por lote e pode ser **desfeita** em até 7 dias (remove transações do lote não alteradas depois). |
| BR-IMP-007 | Categorização: regras do usuário (prioridade) → regras aprendidas de correções → histórico do workspace (descrição normalizada) → dicionário de comerciantes do sistema → sem categoria. Cada sugestão registra a origem. |
| BR-IMP-008 | Ao corrigir a categoria de uma transação, o sistema **oferece** criar regra para futuras ("sempre categorizar 'UBER*' como Transporte"); não cria sem consentimento. |
| BR-IMP-009 | Regras usam `Equals`, `StartsWith` ou `Contains` sobre descrição normalizada (maiúsculas, sem acentos, sem números de documento). Regex de usuário não é permitido (risco de ReDoS). |

## NOTIF — Notificações (resumo; detalhes em `21-notifications.md`)

| ID | Regra |
|---|---|
| BR-NOTIF-001 | Canais MVP: in-app e e-mail. Preferências por usuário, por workspace, por tipo e canal. |
| BR-NOTIF-002 | Notificações são deduplicadas por chave (`tipo + entidade + período`). |
| BR-NOTIF-003 | Notificações de cobrança (pagamento recusado, trial terminando) vão apenas ao Owner e não podem ser totalmente desativadas no e-mail (transacionais). |
| BR-NOTIF-004 | Conteúdo de e-mail não inclui valores financeiros detalhados por padrão (o usuário vê detalhes no app autenticado). |

## DEL — Exclusão e soft delete

| ID | Regra |
|---|---|
| BR-DEL-001 | Entidades financeiras editáveis pelo usuário (transações, contas sem movimento, cartões sem movimento, dívidas, metas, ativos, recorrências, orçamentos) usam **soft delete** (`IsDeleted`, `DeletedAt`, `DeletedByUserId`), invisível nas consultas por filtro global. |
| BR-DEL-002 | Itens excluídos ficam recuperáveis por **30 dias** ("lixeira", V1); depois, job os remove fisicamente, exceto quando referenciados por histórico imutável. |
| BR-DEL-003 | Catálogos (categorias, cartões e contas com movimento) usam **arquivamento**, não exclusão. |
| BR-DEL-004 | `AuditLog`, `PaymentEvent`, eventos de webhook e snapshots são **imutáveis** (sem update/delete pela aplicação). |
| BR-DEL-005 | Excluir conta de usuário (`DeleteMyAccount`) ou workspace segue `12-lgpd.md`: período de carência de 30 dias, depois eliminação/anonimização; registros de cobrança mantidos pelo prazo legal (**NEEDS LEGAL VALIDATION** — retenção fiscal). |

## LGPD — Privacidade (resumo; detalhes em `12-lgpd.md`)

| ID | Regra |
|---|---|
| BR-LGPD-001 | Coletar apenas dados necessários a cada finalidade (minimização). |
| BR-LGPD-002 | `ExportMyData` gera arquivo (JSON + CSV) com dados pessoais do usuário e dados financeiros dos workspaces em que é Owner; link de download expira em 7 dias; limite de 1 solicitação por dia. |
| BR-LGPD-003 | Consentimentos (termos, política de privacidade, comunicações de marketing, Open Finance) são registrados com versão do documento, data/hora e origem; revogáveis quando a base legal for consentimento. |
| BR-LGPD-004 | Analytics de produto não recebe valores financeiros nem descrições de transações. |

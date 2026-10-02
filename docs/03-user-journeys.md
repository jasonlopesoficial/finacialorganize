# 03 — Jornadas do Usuário e UX

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: `02-personas.md`, `04-functional-requirements.md`, `13-subscription-billing.md`.
> Componentes Syncfusion citados são os listados no prompt; propriedades/APIs específicas devem ser confirmadas na documentação oficial do Syncfusion Blazor antes da implementação (**NEEDS VALIDATION** para qualquer detalhe além do nome do componente).

## Parte A — Jornadas

### J1 — Cadastro → Workspace → Meio de pagamento → Trial

```mermaid
flowchart TD
    A["Landing page"] --> B["Criar conta: nome, e-mail, senha"]
    B --> C["E-mail de verificação enviado"]
    C --> D{"E-mail confirmado?"}
    D -- "não" --> C
    D -- "sim" --> E["Escolher tipo: Individual ou Familiar"]
    E --> F["Informações iniciais: nome do workspace, fuso"]
    F --> G["Aceite de Termos de Uso e Política de Privacidade"]
    G --> H["Cadastro do cartão via SDK do gateway (tokenização no navegador)"]
    H --> I{"Gateway aceitou o meio de pagamento?"}
    I -- "não" --> H2["Mensagem clara + tentar outro cartão"] --> H
    I -- "sim" --> J["Backend cria customer + assinatura com trial de 30 dias"]
    J --> K["Webhook confirma: estado Trialing"]
    K --> L["Onboarding financeiro (J2)"]
```

Regras de UX:
- Indicador de progresso em 4 passos: **Conta → Tipo → Pagamento → Pronto**.
- Antes do cartão, texto explícito: "Você não será cobrado hoje. A primeira cobrança de R$ 19,90 ocorre em DD/MM/AAAA. Cancele quando quiser." Data calculada pelo backend.
- Os campos de cartão são renderizados pelo componente/SDK do gateway; o servidor só recebe o token (ver `CLAUDE.md` §6).
- Se o webhook demorar, a UI mostra estado "Ativando sua conta..." e consulta o backend; nunca assume sucesso pelo retorno do front-end.
- E-mails disparados: `VerifyEmail`, `Welcome`, `TrialStarted`.

### J2 — Onboarding financeiro e diagnóstico inicial

Wizard de etapas curtas, salvável a qualquer momento (o usuário pode pular e voltar). Cada resposta alimenta entidades reais, não um questionário descartável.

| Etapa | Pergunta | Gera |
|---|---|---|
| 1. Renda | Qual sua renda mensal líquida? É fixa, variável ou mista? Quando costuma receber? Outras fontes? | `RecurringTransaction` de receita (valor estimado se variável) |
| 2. Família | Quantas pessoas dependem dessa renda? | Perfil do workspace |
| 3. Contas | Quais contas bancárias/carteiras você usa? Saldo atual aproximado? | `Account` com saldo inicial |
| 4. Cartões | Quais cartões? Limite, fechamento, vencimento, valor da fatura atual | `CreditCard` + fatura aberta estimada |
| 5. Compromissos fixos | Aluguel, condomínio, energia, internet, escola, assinaturas... | `RecurringTransaction` de despesa |
| 6. Dívidas | Financiamento? Empréstimo? Cheque especial? Parcelamentos? Dívidas atrasadas? | `Debt` (saldo, parcela, taxa se souber) |
| 7. Reserva e investimentos | Tem reserva? Investimentos? Valor aproximado | `Account` tipo investimento / `Asset` |
| 8. Objetivos | Sair das dívidas, organizar, reserva, imóvel, veículo, viagem, investir, aposentadoria, educação, outro | Prioridades do plano; `Goal` em rascunho |

```mermaid
flowchart LR
    S["Início"] --> R["Renda"] --> FAM["Dependentes"] --> AC["Contas"] --> CC["Cartões"]
    CC --> FX["Compromissos fixos"] --> DB["Dívidas"] --> RS["Reserva e investimentos"] --> OB["Objetivos"]
    OB --> DG["Diagnóstico inicial"]
    DG --> DASH["Dashboard adaptado ao FinancialStage"]
```

**Diagnóstico inicial v0 (MVP)** — 4 indicadores calculados pelo `FinancialHealthEngine` com os dados informados, cada um com classificação, explicação e próxima ação:

1. Margem de fluxo mensal (`CashFlowMargin`) = (renda − despesas fixas − parcelas) / renda.
2. Comprometimento com dívidas (`DebtServiceRatio`) = parcelas de dívidas / renda.
3. Uso de cartão (`CreditCardUtilization`) = faturas abertas / limite total.
4. Cobertura de reserva (`EmergencyFundCoverage`) = reserva / despesas essenciais mensais.

A tela de diagnóstico mostra: "Onde você está" (indicadores), "Por que" (decomposição), "Próximo passo" (1 ação principal + 2 secundárias) e o aviso de premissas ("valores informados por você, aproximados").

### J3 — Primeiro acesso com checklist

O dashboard nunca aparece vazio. Enquanto o checklist não estiver completo, ele ocupa o topo.

```
Seu progresso                                   ▓▓▓▓▓░░░  3 de 8
✓ Conta criada
✓ Perfil financeiro
✓ Adicionar conta
○ Adicionar cartão              [Adicionar]
○ Registrar renda               [Registrar]
○ Registrar despesas            [Lançar]
○ Informar dívidas              [Informar]  · Não tenho dívidas
○ Receber diagnóstico           (disponível após renda e despesas)
```

Itens podem ser marcados como "não se aplica" (ex.: sem cartão), contando como concluídos.

### J4 — Convite familiar

```mermaid
sequenceDiagram
    actor O as "Owner"
    participant W as "Web App"
    participant B as "Backend"
    participant E as "E-mail"
    actor C as "Convidado"
    O->>W: Informa e-mail e papel (Admin, Member, Viewer)
    W->>B: CreateInvitation
    B->>B: Valida permissão, limite de membros, convite duplicado
    B->>E: Envia Invitation com token de uso único (expira em 7 dias)
    E-->>C: E-mail com link
    C->>W: Abre link
    alt Já possui conta
        W->>B: Login e AcceptInvitation
    else Não possui conta
        W->>B: Cadastro com e-mail do convite (sem pagamento) e AcceptInvitation
    end
    B->>B: Cria WorkspaceMember e AuditLog
    B-->>O: Notificação "Convite aceito"
```

Regras: cada pessoa tem login próprio; nunca compartilhar senha; o convidado não paga (assinatura pertence ao workspace, decisão D2 pendente); o Owner pode revogar convite pendente e remover membros; membro removido perde acesso imediatamente (circuitos Blazor ativos revalidados).

### J5 — Lançar despesa

```mermaid
flowchart TD
    A["Botão + Lançamento (atalho N)"] --> B["Diálogo: tipo Despesa"]
    B --> C["Valor, descrição, data"]
    C --> D["Categoria sugerida pelo CategorizationEngine (regras e histórico)"]
    D --> E["Conta ou cartão"]
    E --> F{"Mais opções?"}
    F -- "não" --> G["Salvar"]
    F -- "sim" --> H["Competência, tags, observações, anexo, recorrência, parcelamento, divisão"]
    H --> G
    G --> I["Validação server-side"]
    I --> J["Toast de confirmação + impacto no orçamento da categoria"]
```

Campos essenciais visíveis por padrão: valor, descrição, data, categoria, conta/cartão. Demais campos ficam em "Mais opções" (progressive disclosure). Status padrão: `Paid` se data ≤ hoje, `Pending` se futura (editável).

### J6 — Compra parcelada no cartão

Exemplo: Notebook R$ 6.000 em 10x no cartão com fechamento dia 25 e vencimento dia 5, compra em 28/10.

```mermaid
flowchart LR
    A["Despesa no cartão, 10x"] --> B["InstallmentEngine calcula 10 parcelas de R$ 600,00"]
    B --> C["Compra após fechamento: 1ª parcela na fatura de novembro"]
    C --> D["Parcelas 2..10 nas faturas seguintes"]
    D --> E["Limite disponível reduzido em R$ 6.000"]
    E --> F["Faturas futuras entram no CashFlowEngine"]
```

UX: pré-visualização das parcelas antes de salvar (tabela mês/fatura/valor); diferença de centavos na primeira parcela; edição do grupo com opções "somente esta", "esta e as próximas", "todas".

### J7 — "Posso comprar?"

```mermaid
flowchart TD
    A["Produto, valor, forma: à vista, cartão Nx, Pix"] --> B["Simulação sem gravar dados"]
    B --> C["Impacto no orçamento da categoria"]
    B --> D["Impacto no fluxo de caixa: menor saldo projetado e data"]
    B --> E["Comprometimento de renda com parcelas"]
    B --> F["Atraso estimado nas metas"]
    B --> G["Atraso na data livre de dívidas"]
    C & D & E & F & G --> H["Cenários: à vista · parcelado · adiar 2 meses · não comprar"]
    H --> I["Usuário decide: registrar compra ou descartar"]
```

Nunca responde "sim" ou "não". Mostra consequências por cenário, com "Como calculamos?" e premissas.

### J8 — Plano de dívidas

```mermaid
flowchart TD
    A["Dívidas cadastradas"] --> B["Valor mensal disponível para dívidas (sugerido pelo fluxo; editável)"]
    B --> C["Aporte extra mensal opcional"]
    C --> D["Aporte pontual opcional, ex.: bônus em dezembro (V1)"]
    D --> E["DebtEngine simula Avalanche, Snowball, Liberação de fluxo, Personalizada"]
    E --> F["Comparação: prazo, total pago, juros, economia, data livre de dívidas"]
    F --> G["Usuário escolhe estratégia"]
    G --> H["DebtPlan ativo: ordem de ataque, próximo pagamento, progresso"]
    H --> I["Pagamentos registrados atualizam o plano; desvios geram replanejamento"]
```

### J9 — Importação de extrato (V1, candidata ao fim do MVP)

```mermaid
flowchart LR
    U["Upload OFX, CSV ou Excel"] --> L["Leitura"] --> P["Preview"]
    P --> M["Mapeamento de colunas (CSV/Excel)"]
    M --> C["Categorização sugerida"]
    C --> DUP["Detecção de duplicados"]
    DUP --> R["Revisão: aceitar, editar, ignorar"]
    R --> CONF["Confirmação"] --> IMP["Importação + AuditLog"]
```

Nunca importa sem revisão quando há ambiguidade (colunas incertas, possíveis duplicados, categoria sem confiança). Importação é desfazível por lote.

---

## Parte B — UX

### B1. Arquitetura de informação

```mermaid
flowchart TD
    ROOT["App do cliente"] --> HOME["Início (Dashboard)"]
    ROOT --> MOV["Movimentações"]
    MOV --> TX["Transações"]
    MOV --> REC["Recorrências"]
    MOV --> IMPT["Importar"]
    ROOT --> CTS["Contas e Cartões"]
    CTS --> ACC["Contas"]
    CTS --> CARDS["Cartões e Faturas"]
    ROOT --> PLAN["Planejamento"]
    PLAN --> BUD["Orçamento"]
    PLAN --> CF["Fluxo de caixa"]
    PLAN --> BUY["Posso comprar?"]
    ROOT --> DEBT["Dívidas"]
    DEBT --> DL["Minhas dívidas"]
    DEBT --> DP["Plano de quitação"]
    ROOT --> GOALS["Metas e Reserva"]
    ROOT --> WEALTH["Patrimônio"]
    ROOT --> HEALTH["Saúde financeira e Insights"]
    ROOT --> REP["Relatórios"]
    ROOT --> SET["Configurações"]
    SET --> WS["Workspace e membros"]
    SET --> SUB["Assinatura"]
    SET --> CAT["Categorias e Tags"]
    SET --> NOT["Notificações"]
    SET --> PRIV["Privacidade e dados"]
```

Navegação:
- Desktop: `SfSidebar` fixo (recolhível) com as seções acima; cabeçalho com seletor de workspace, botão **+ Lançamento**, notificações e menu do usuário.
- Mobile (< 768 px): barra inferior com 4 itens (Início, Movimentações, Planejamento, Mais) + botão flutuante **+**; `SfSidebar` como drawer para "Mais".
- O modo recuperação reordena a navegação: **Plano de recuperação** sobe para o segundo item.

### B2. Progressive disclosure

Cada card e cada tela seguem três camadas:

1. **O que preciso saber** — número principal + frase curta ("Você deve fechar o mês com R$ 820 positivos").
2. **Por que aconteceu** — ao expandir ou passar o foco: decomposição ("Saldo R$ 2.100 + receitas R$ 0 − contas R$ 980 − fatura R$ 300"), via `SfTooltip` ou painel expansível; link "Como calculamos?".
3. **O que posso fazer** — 1 ação principal (botão) + ações secundárias (links).

### B3. Wireframes

Legenda de componentes: `[Grid]` SfGrid · `[Chart]` SfChart · `[Pie]` SfAccumulationChart · `[Dialog]` SfDialog · `[Toast]` SfToast · `[Layout]` SfDashboardLayout · `[Tabs]` SfTabs · `[Progress]` SfProgressBar · `[Skel]` SfSkeleton · `[Tip]` SfTooltip · `[Date]` SfDatePicker · `[DDL]` SfDropDownList · `[Num]` SfNumericTextBox · `[Form]` SfDataForm.

#### W1 — Dashboard (fluxo positivo) — `[Layout]` com painéis reordenáveis; `[Skel]` durante carregamento

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Bom dia, Juliana.                     Workspace: Pessoal ▾   [+ Lançamento]  │
├──────────────────────────────┬───────────────────────────────────────────────┤
│ SALDO TOTAL                  │ PREVISÃO DE FECHAMENTO DO MÊS                 │
│ R$ 18.420,55                 │ + R$ 3.140   (receitas 14.000 − desp. 10.860) │
│ 4 contas · [ver contas]      │ [Tip] Como calculamos?                        │
├──────────────────────────────┴───────────────────────────────────────────────┤
│ RECEITAS R$ 14.000   DESPESAS R$ 7.230   RESULTADO + R$ 6.770   (mês atual)  │
├──────────────────────────────┬───────────────────────────────────────────────┤
│ PRÓXIMAS CONTAS (7 dias)     │ FATURA NUBANK · fecha em 4 dias               │
│ 10/10 Condomínio   R$ 850    │ R$ 2.310 de R$ 8.000  [Progress] 29%          │
│ 12/10 Internet     R$ 120    │ Próximas: nov R$ 1.100 · dez R$ 900           │
│ [Grid compacto] [ver todas]  │ [ver fatura]                                  │
├──────────────────────────────┼───────────────────────────────────────────────┤
│ ORÇAMENTO DO MÊS             │ PROJEÇÃO 90 DIAS  [Chart linha/área]          │
│ Alimentação ▓▓▓▓▓▓░ 78%      │ ╱‾‾╲__╱‾‾‾╲___╱‾‾  menor saldo: R$ 9.200 (05/12)│
│ Transporte  ▓▓▓░░░░ 45%      │ [ver fluxo de caixa]                          │
│ Lazer       ▓▓▓▓▓▓▓ 96% ⚠    │                                               │
├──────────────────────────────┼───────────────────────────────────────────────┤
│ SAÚDE FINANCEIRA             │ METAS                                         │
│ Taxa de poupança 22% ● Boa   │ Entrada do apê  ▓▓▓░░░ 41% · no ritmo         │
│ Reserva 6,2 meses  ● Ótima   │ Viagem          ▓▓▓▓▓░ 80% · 2 meses          │
│ [ver indicadores]            │ [ver metas]                                   │
├──────────────────────────────┴───────────────────────────────────────────────┤
│ INSIGHTS                                                                     │
│ • Seus gastos com delivery aumentaram 32% em relação à média de 6 meses.     │
│   [ver transações]  [criar orçamento]                                        │
└──────────────────────────────────────────────────────────────────────────────┘
```

#### W2 — Dashboard em modo recuperação (endividado / déficit)

Ativado quando `FinancialStage` = `Organized` com déficit ou há dívidas em atraso/caras. A prioridade visual muda para o plano.

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Olá, Carla. Vamos cuidar disso juntos, um passo de cada vez.                 │
├──────────────────────────────────────────────────────────────────────────────┤
│ SEU PLANO DE RECUPERAÇÃO                    Etapa 2 de 7: Eliminar o déficit │
│ [Progress steps] ●●○○○○○                                                     │
│ Próxima ação: reduzir R$ 380/mês em despesas não essenciais.                 │
│ [Ver plano]                       Por que esta etapa? [Tip]                  │
├──────────────────────────────┬───────────────────────────────────────────────┤
│ ATENÇÃO NOS PRÓXIMOS 30 DIAS │ DÍVIDAS                                       │
│ Seu saldo poderá ficar       │ Total: R$ 23.400 · 4 dívidas · 1 em atraso    │
│ negativo em 18/12.           │ Livre de dívidas (Avalanche + R$ 300/mês):    │
│ Causa: fatura Itaú R$ 1.850  │ mar/2029 · juros estimados R$ 6.120           │
│ [Chart] [ver detalhes]       │ [Comparar estratégias]                        │
├──────────────────────────────┼───────────────────────────────────────────────┤
│ CONTAS A PAGAR               │ ORÇAMENTO ESSENCIAL                           │
│ [Grid compacto, atrasadas    │ Essenciais 72% da renda (meta ≤ 60%)          │
│  com ícone + texto "Atrasada"]│ [ver orçamento]                              │
├──────────────────────────────┴───────────────────────────────────────────────┤
│ Saldo, receitas e despesas do mês (recolhido)  [expandir]                    │
└──────────────────────────────────────────────────────────────────────────────┘
```

#### W3 — Transações — `[Grid]` com paginação/filtro server-side

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Transações              Out/2026 ◀ ▶   [Date período] [DDL conta] [DDL cat.] │
│ Buscar...                  Tags ▾  Membro ▾  Status ▾       [+ Lançamento]   │
├──────────────────────────────────────────────────────────────────────────────┤
│ Receitas R$ 14.000 · Despesas R$ 7.230 · Resultado + R$ 6.770 (filtro atual) │
├────────┬──────────────────────┬─────────────┬──────────────┬────────┬────────┤
│ Data   │ Descrição            │ Categoria   │ Conta/Cartão │ Valor  │ Status │
│ 08/10  │ iFood                │ Alimentação │ Nubank       │ −62,90 │ Pago   │
│ 05/10  │ Salário              │ Salário     │ Itaú CC      │+14.000 │ Pago   │
│ 05/10  │ Notebook (3/10)      │ Compras     │ Nubank       │ −600,00│ Fatura │
│ 10/10  │ Condomínio           │ Moradia     │ Itaú CC      │ −850,00│ Pendente│
└────────┴──────────────────────┴─────────────┴──────────────┴────────┴────────┘
Ações por linha: editar ([Dialog] + [Form]), duplicar, marcar como pago, excluir.
Edição em lote: categoria, tags, status. Mobile: grid vira lista de cards.
```

#### W4 — Cartão e fatura — `[Tabs]` por fatura (Atual / Próximas / Fechadas)

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Nubank (Mastercard) · fecha dia 25 · vence dia 5 · paga com Itaú CC          │
│ Limite R$ 8.000 · usado R$ 5.910 · disponível R$ 2.090  [Progress] 74%       │
├──────────────────────────────────────────────────────────────────────────────┤
│ [Tabs] Out/2026 (aberta) | Nov/2026 | Dez/2026 | ... | Fechadas              │
│ Fatura out: R$ 2.310 · vence 05/11 · status Aberta    [Pagar fatura]         │
│ [Grid] lançamentos da fatura                                                 │
├──────────────────────────────────────────────────────────────────────────────┤
│ PARCELAMENTOS ATIVOS                                                         │
│ Notebook 3/10 R$ 600 · termina em jul/2027                                   │
│ [Chart barras empilhadas] faturas projetadas por mês (parcelas + recorrentes)│
└──────────────────────────────────────────────────────────────────────────────┘
```

"Pagar fatura" abre `[Dialog]`: valor (total, mínimo, outro com `[Num]`), conta de origem, data. Pagamento parcial informa claramente que o restante pode gerar rotativo e sugere cadastrá-lo como dívida.

#### W5 — Dívidas e simulador — `[Tabs]` Minhas dívidas | Comparar estratégias | Meu plano

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Dívidas · Total R$ 23.400 · parcelas R$ 1.540/mês · 1 em atraso              │
├──────────────────────────────────────────────────────────────────────────────┤
│ Valor mensal para dívidas: [Num R$ 1.540]  Extra mensal: [Num R$ 300]        │
│ Aporte pontual (V1): [Num R$ 5.000] em [Date dez/2026]                       │
├───────────────┬──────────┬──────────┬─────────────┬──────────────────────────┤
│ Estratégia    │ Prazo    │ Juros    │ Total pago  │ Livre de dívidas em      │
│ Avalanche ★   │ 29 meses │ R$ 6.120 │ R$ 29.520   │ mar/2029                 │
│ Snowball      │ 30 meses │ R$ 6.890 │ R$ 30.290   │ abr/2029                 │
│ Liberar fluxo │ 32 meses │ R$ 7.400 │ R$ 30.800   │ jun/2029                 │
│ Mínimo apenas │ 48 meses │ R$ 12.300│ R$ 35.700   │ out/2030                 │
├───────────────┴──────────┴──────────┴─────────────┴──────────────────────────┤
│ [Chart linhas] saldo devedor total por mês, uma série por estratégia         │
│ (séries distinguidas também por padrão de traço e marcador, não só por cor)  │
│ ★ menor juros estimado. Premissas: taxas informadas, sem novas dívidas...    │
│ [Escolher estratégia]                                                        │
└──────────────────────────────────────────────────────────────────────────────┘
```

Valores do wireframe são ilustrativos de layout, não resultados de cálculo.

#### W6 — Fluxo de caixa — `[Tabs]` 30d | 60d | 90d | 6m | 12m

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Fluxo de caixa projetado · 90 dias · contas: todas ▾                         │
│ ⚠ Seu saldo poderá ficar negativo em 18/12 (−R$ 420).                        │
│   Evento: fatura Itaú R$ 1.850 em 18/12. [O que posso fazer?]                │
├──────────────────────────────────────────────────────────────────────────────┤
│ [Chart área] saldo projetado por dia; faixa abaixo de zero destacada com     │
│ hachura + rótulo; marcadores nos eventos relevantes                          │
├──────────────────────────────────────────────────────────────────────────────┤
│ [Grid] eventos: data · descrição · origem (recorrência/parcela/fatura/dívida)│
│        · entrada · saída · saldo após                                        │
├──────────────────────────────────────────────────────────────────────────────┤
│ Como calculamos: saldo atual + receitas previstas − contas − faturas         │
│ − parcelas de dívidas = saldo projetado. Premissas [ver]                     │
└──────────────────────────────────────────────────────────────────────────────┘
```

#### W7 — "Posso comprar?"

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Posso comprar?                                                               │
│ Produto [Notebook]  Valor [Num 5.000]  Forma [DDL Cartão Nubank] [10]x       │
│ Categoria [DDL Compras]  Data [Date]                         [Simular]       │
├──────────────────────────────────────────────────────────────────────────────┤
│ CENÁRIOS                 À vista   10x cartão   Adiar 2 meses   Não comprar   │
│ Menor saldo projetado    R$ −1.200 R$ 640       R$ 1.900        R$ 2.300      │
│ Data do menor saldo      15/10     18/12        05/01           05/12         │
│ Renda comprometida/mês   —         +10%         +10% (a partir) —             │
│ Orçamento Compras        estoura   ok           ok              ok            │
│ Meta Viagem              +3 meses  +1 mês       +1 mês          no ritmo      │
│ Data livre de dívidas    —         +2 meses     +1 mês          mar/2029      │
├──────────────────────────────────────────────────────────────────────────────┤
│ [Chart] saldo projetado por cenário  · Como calculamos? · Premissas          │
│ [Registrar esta compra]  [Descartar]                                         │
└──────────────────────────────────────────────────────────────────────────────┘
```

Valores ilustrativos. Cenários com risco usam ícone + texto, além de cor.

#### W8 — Onboarding — wizard em tela cheia, uma pergunta por vez

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ Passo 1 de 8 · Renda                       [Progress linear] ▓▓░░░░░░        │
│                                                                              │
│  Qual sua renda mensal líquida?                                              │
│  [Num R$ ______ ]                                                            │
│                                                                              │
│  Sua renda é:  ( ) Fixa   ( ) Variável   ( ) Mista                           │
│  Quando costuma receber? [DDL dia 5 / 5º dia útil / datas variadas]          │
│                                                                              │
│  Por que perguntamos? [Tip] Para projetar seu fluxo de caixa.                │
│                                                                              │
│  [Voltar]                      [Pular por agora]            [Continuar]      │
└──────────────────────────────────────────────────────────────────────────────┘
```

### B4. Empty states

Todo empty state tem: ilustração discreta, uma frase de valor, uma ação principal e, quando útil, um exemplo explicativo (sem dados fictícios misturados aos reais).

| Tela | Mensagem | Ação |
|---|---|---|
| Transações | "Registre seus gastos para descobrir para onde seu dinheiro está indo." | + Lançamento · Importar extrato |
| Cartões | "Cadastre seus cartões para prever faturas e parcelas futuras." | Adicionar cartão |
| Dívidas | "Informe suas dívidas para descobrir o caminho mais rápido e barato para quitá-las." | Adicionar dívida · Não tenho dívidas |
| Orçamento | "Defina quanto quer gastar por categoria. Sugerimos valores com base na sua média." | Criar orçamento |
| Fluxo de caixa | "Precisamos da sua renda e contas fixas para projetar o futuro." | Completar perfil |
| Metas | "O que você quer conquistar?" | Criar meta |

### B5. Acessibilidade (WCAG 2.2 AA)

- Contraste mínimo 4,5:1 (texto) e 3:1 (componentes e gráficos).
- Nunca depender só de cor: status com ícone + texto; séries de gráfico com padrão de traço/marcador; valores negativos com sinal "−" além da cor.
- Navegação completa por teclado; foco visível; ordem lógica; atalhos documentados (N = novo lançamento, / = busca), desativáveis.
- Rótulos e `aria-*` adequados; gráficos acompanhados de tabela de dados alternativa ou resumo textual.
- Alvos de toque ≥ 24×24 px (critério 2.5.8), preferencialmente 44×44 px no mobile.
- Zoom de 200% e reflow em 320 px sem perda de conteúdo.
- Respeitar `prefers-reduced-motion`; sem animações essenciais.
- Mensagens de validação associadas ao campo e anunciadas por leitores de tela; `SfToast` não é o único canal de erro.
- Valores monetários com formatação `pt-BR` e leitura correta por leitor de tela ("R$ 1.234,56").
- Suporte aos componentes Syncfusion a teclado/ARIA deve ser verificado por componente. **NEEDS VALIDATION**.

### B6. Design system (sobre Syncfusion)

Camada própria em `FinancialApp.Web/Components/DesignSystem`: componentes de produto (`MoneyText`, `KpiCard`, `ExplainPanel`, `StatusBadge`, `EmptyState`, `ProgressChecklist`, `StageBanner`) que encapsulam Syncfusion e tokens. Tema Syncfusion customizado via variáveis CSS/Theme Studio (**NEEDS VALIDATION** do mecanismo exato de customização na versão adotada).

**Tokens de cor (propostos; validar contraste):**

| Token | Uso | Claro | Escuro |
|---|---|---|---|
| `--color-primary` | Ações, marca | `#1F5E5B` (verde-petróleo) | `#5FB3AC` |
| `--color-surface` | Fundo de cards | `#FFFFFF` | `#16201F` |
| `--color-background` | Fundo da página | `#F5F7F6` | `#0E1514` |
| `--color-text` | Texto principal | `#1A2422` | `#E6EDEB` |
| `--color-text-muted` | Texto secundário | `#55625F` | `#9AA8A5` |
| `--color-positive` | Receitas, progresso | `#2E7D4F` | `#6CC292` |
| `--color-negative` | Despesas, déficit | `#B3412E` | `#F08A75` |
| `--color-warning` | Alertas de orçamento | `#9A6700` | `#E3B341` |
| `--color-info` | Informação, projeções | `#2F5D9A` | `#7FA8E0` |

Paleta categórica para gráficos: 8 cores com contraste validado, ordem fixa, reutilizada em todos os gráficos.

**Tipografia:** família sans-serif com algarismos tabulares (`font-variant-numeric: tabular-nums`) para valores; escala 12 / 14 / 16 (base) / 20 / 24 / 32 / 40 px; peso 400 (texto), 600 (títulos e valores-chave).

**Espaçamento:** escala de 4 px (4, 8, 12, 16, 24, 32, 48, 64). **Raio:** 8 px (cards), 6 px (inputs). **Elevação:** 2 níveis, sombras suaves. **Breakpoints:** 480, 768, 1024, 1440 px.

**Tom de voz:**
- Claro, calmo, respeitoso; frases curtas; "você".
- Sem culpa ("Você gastou demais!" → "Os gastos com lazer passaram do planejado em R$ 120.").
- Sem promessa ("Você vai quitar em 2029" → "Mantendo este ritmo, a estimativa é mar/2029.").
- Sempre um próximo passo.
- Jargão financeiro explicado no primeiro uso (tooltip com o glossário).

**Gamificação discreta:**
- Marcos: "Primeira dívida quitada", "Reserva de 1 mês", "3 meses dentro do orçamento", "Meta concluída".
- Feedback: barra de progresso, mensagem breve de reconhecimento, sem pontos, moedas, avatares ou rankings.
- Sequências de consistência (ex.: "4 semanas registrando gastos") opcionais e desativáveis.

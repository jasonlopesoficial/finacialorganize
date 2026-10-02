# 02 — Personas

> Status: rascunho v0.1 · 2026-10-01. Personas são **hipóteses** construídas a partir de padrões comuns do público brasileiro; devem ser validadas com entrevistas e dados reais de uso. Nomes e detalhes são fictícios.

## Resumo

| Persona | Workspace | `FinancialStage` típico | Funcionalidade-chave | Release que a atende |
|---|---|---|---|---|
| Carla — endividada | Individual | Unorganized / Organized com déficit | Plano de recuperação, dívidas | MVP (parcial), V1 |
| Família Souza | Family | Organized | Contas compartilhadas, orçamento, convites | MVP, V2 (avançado) |
| Rafael — autônomo | Individual | Organized / PositiveCashFlow | Fluxo de caixa com renda variável | MVP, V1 |
| Juliana — organizada | Individual | EmergencyFundBuilt | Metas, patrimônio | V1 |
| Marcos — parcelador | Individual | Organized | Cartões, parcelas futuras, "Posso comprar?" | MVP, V1 |
| Dona Lúcia — aposentada | Individual ou membro de Family | PositiveCashFlow | Simplicidade, contas recorrentes | MVP |

---

## P1 — Carla, 34, analista administrativa (endividada)

- **Renda:** CLT, salário fixo líquido de R$ 4.200, recebe no 5º dia útil.
- **Situação:** 2 cartões no rotativo, cheque especial usado todo mês, empréstimo pessoal de R$ 9.000 em 24x. Não sabe o total que deve.
- **Comportamento:** evita abrir o app do banco; paga o mínimo da fatura; sente vergonha.
- **Objetivo:** "Quero saber quanto devo de verdade e quando vou sair disso."
- **Dores:** juros altos, falta de visão consolidada, medo de olhar os números.
- **O que o produto precisa fazer:** onboarding curto que capture dívidas sem julgamento; dashboard em **modo recuperação**; comparação Avalanche × Snowball; data estimada sem dívidas; tom acolhedor.
- **Critério de sucesso:** em 60 dias, déficit mensal zerado e plano de quitação ativo.

## P2 — Família Souza: André (41) e Patrícia (39), dois filhos (8 e 13)

- **Renda:** André CLT R$ 7.500; Patrícia professora R$ 4.800; total R$ 12.300.
- **Situação:** financiamento imobiliário, escola particular, um cartão cada um, gastos espalhados. Discussões sobre "para onde vai o dinheiro".
- **Comportamento:** Patrícia organiza; André lança pouco. Filho de 13 recebe mesada.
- **Objetivo:** "Ver as finanças da casa juntos, cada um com seu acesso."
- **Dores:** falta de transparência entre o casal, contas duplicadas, esquecer vencimentos.
- **O que o produto precisa fazer:** workspace Familiar, convite por e-mail, papéis (Patrícia `Owner`, André `Admin`), `CreatedByUserId` em cada lançamento, orçamento por categoria, lembretes de vencimento. Filhos menores **sem login** (ver `ANALYSIS.md` — **NEEDS LEGAL VALIDATION**).
- **Critério de sucesso:** ambos lançando ao menos semanalmente; orçamento mensal respeitado em 80% das categorias.

## P3 — Rafael, 29, designer freelancer (renda variável)

- **Renda:** variável, entre R$ 3.000 e R$ 11.000/mês, recebimentos em datas irregulares, MEI.
- **Situação:** meses de fartura seguidos de aperto; usa cartão para "segurar" meses fracos.
- **Objetivo:** "Saber se vou ter dinheiro para pagar tudo nos próximos meses."
- **Dores:** incerteza, não sabe quanto pode gastar em mês bom.
- **O que o produto precisa fazer:** renda do tipo variável no onboarding, receitas previstas com valor estimado, projeção de 90 dias com alerta de déficit, sugestão de "colchão" baseada na média dos meses fracos (calculada, explicada).
- **Critério de sucesso:** nenhum saldo negativo surpresa em 3 meses.

## P4 — Juliana, 36, engenheira (organizada, quer investir)

- **Renda:** R$ 14.000 fixos.
- **Situação:** sem dívidas, reserva de 6 meses, investe sem planejamento; quer comprar imóvel em 5 anos.
- **Objetivo:** "Acompanhar meu patrimônio e saber se estou no ritmo para a entrada do apartamento."
- **Dores:** planilhas manuais, falta de visão de evolução patrimonial.
- **O que o produto precisa fazer:** metas com contribuição mensal calculada, patrimônio líquido com histórico, taxa de poupança, relatórios. Não espera recomendação de investimentos (e o produto não a dará).
- **Critério de sucesso:** atualização mensal do patrimônio; meta "Entrada do apartamento" no ritmo.

## P5 — Marcos, 27, vendedor (parcelador)

- **Renda:** R$ 3.200 fixo + comissão variável média de R$ 1.200.
- **Situação:** 9 compras parceladas ativas em 2 cartões; fatura consome 55% da renda; não está inadimplente, mas o fluxo está apertado.
- **Objetivo:** "Quero saber quando minhas parcelas acabam e se posso comprar um celular novo."
- **Dores:** perde a noção do comprometimento futuro.
- **O que o produto precisa fazer:** projeção de faturas futuras, linha do tempo de parcelas, `CreditCardUtilization`, simulador "Posso comprar?" mostrando impacto mês a mês.
- **Critério de sucesso:** comprometimento da fatura abaixo de 30% da renda em 6 meses.

## P6 — Dona Lúcia, 67, aposentada

- **Renda:** aposentadoria de R$ 2.900 + aluguel de um imóvel R$ 1.100.
- **Situação:** contas fixas, consignado, ajuda netos. Pouca familiaridade digital; a filha a ajuda.
- **Objetivo:** "Não esquecer nenhuma conta e saber quanto sobra."
- **Dores:** telas complexas, letras pequenas.
- **O que o produto precisa fazer:** contas recorrentes, lembretes por e-mail, interface legível (zoom 200% sem quebra, contraste AA), possibilidade de a filha participar com papel `Admin` num workspace Familiar.
- **Critério de sucesso:** todas as contas recorrentes pagas em dia por 3 meses.

## Anti-persona

- **Investidor ativo** que precisa de cotações em tempo real, carteira de ações e IR de renda variável: fora do escopo.
- **Pequena empresa** buscando ERP/contabilidade: fora do escopo.

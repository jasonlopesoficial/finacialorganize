# ADR-004 — Syncfusion Blazor como biblioteca de componentes

- **Status:** Aceito com risco (licença pendente — decisão D3)
- **Data:** 2026-10-01

## Context
O produto precisa de grids com paginação server-side, gráficos (linhas, barras, pizza/rosca), dashboards, diálogos, toasts, date pickers, numeric inputs e formulários. Construir esses componentes do zero é caro. O requisito de produto define Syncfusion Blazor como biblioteca principal.

## Decision
Usar **Syncfusion Blazor** (pacotes individuais por componente, não o pacote completo) envolvido por um **Design System próprio** (`Components/DesignSystem`, prefixo `Fa`), que fixa tema, tokens (cores, espaçamento, tipografia), formatação monetária e acessibilidade. Páginas usam preferencialmente os wrappers `Fa*`; uso direto de `Sf*` é permitido quando o wrapper não agrega valor. Chave de licença lida de variável de ambiente `SYNCFUSION_LICENSE_KEY`, nunca versionada.

Componentes previstos: `SfGrid`, `SfChart`, `SfAccumulationChart`, `SfDialog`, `SfToast`, `SfDatePicker`, `SfDropDownList`, `SfNumericTextBox`, `SfProgressBar`, `SfSidebar`, `SfTabs`, `SfDashboardLayout`, `SfDataForm`, `SfSkeleton`, `SfTooltip`. A API exata de cada um deve ser consultada na documentação oficial antes do uso (regra "não inventar").

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Syncfusion (escolhida) | Catálogo amplo e coeso; grids e charts maduros; suporte comercial | Licença comercial fora da Community; peso de bundles; lock-in |
| MudBlazor | Open source (MIT), Material | Grid/charts menos completos; visual Material marcante |
| Radzen Blazor | Open source, bom grid | Gráficos e dashboard menos completos |
| Telerik / DevExpress | Maduros | Licença paga desde o início |
| Componentes próprios + Chart.js | Controle total | Alto custo de desenvolvimento e acessibilidade |

## Consequences
- **Risco de licença (RSK):** a Syncfusion Community License é gratuita para organizações com menos de US$ 1 milhão de receita bruta anual, até 5 desenvolvedores, até 10 funcionários e que nunca receberam mais de US$ 3 milhões de capital externo. Ao ultrapassar os critérios, a licença comercial passa a ser obrigatória. **NEEDS VALIDATION:** elegibilidade atual da empresa e leitura do EULA vigente antes do uso em produção.
- O Design System isola a aplicação: uma eventual troca de biblioteca afeta principalmente os wrappers.
- Localização pt-BR dos componentes deve usar os recursos oficiais da Syncfusion (NEEDS VALIDATION do mecanismo na versão adotada).
- Nenhuma outra biblioteca de UI concorrente sem novo ADR.
- Fontes: https://www.syncfusion.com/products/communitylicense · https://www.syncfusion.com/license/studio/30.2.4/syncfusion_essential_studio_eula.pdf

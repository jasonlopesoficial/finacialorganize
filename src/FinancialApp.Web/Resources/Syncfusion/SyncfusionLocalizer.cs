using System.Resources;
using Syncfusion.Blazor;

namespace FinancialApp.Web.Resources.Syncfusion;

/// <summary>
/// Textos dos componentes Syncfusion (grade, paginação, filtros, gráficos) na cultura da requisição (pt-BR).
/// Lê os arquivos oficiais do repositório <c>syncfusion/blazor-locale</c> embutidos no assembly.
/// </summary>
public sealed class SyncfusionLocalizer : ISyncfusionStringLocalizer
{
    private static readonly ResourceManager Resources = new("FinancialApp.Web.Resources.Syncfusion.SfResources", typeof(SyncfusionLocalizer).Assembly);

    public ResourceManager ResourceManager => Resources;

    public string GetText(string key) => Resources.GetString(key) ?? key;
}

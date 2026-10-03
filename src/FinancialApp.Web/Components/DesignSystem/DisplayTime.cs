namespace FinancialApp.Web.Components.DesignSystem;

/// <summary>
/// Instantes (UTC) exibidos no fuso do produto, nunca no do servidor: o contêiner roda em UTC, e às 21h de Brasília
/// "hoje" já seria amanhã. Todos os workspaces usam America/Sao_Paulo no MVP (fuso configurável fica para depois).
/// </summary>
public static class DisplayTime
{
    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static DateTimeOffset ToBrasilia(this DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Brasilia);
}

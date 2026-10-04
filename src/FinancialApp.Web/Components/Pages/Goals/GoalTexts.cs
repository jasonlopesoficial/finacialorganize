using System.Globalization;
using FinancialApp.Domain.Engines.Goals;
using FinancialApp.Domain.Goals;

namespace FinancialApp.Web.Components.Pages.Goals;

/// <summary>Textos e cores das metas, compartilhados pela lista e pelo detalhe.</summary>
public static class GoalTexts
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static readonly GoalType[] Types = Enum.GetValues<GoalType>();

    public static string TypeName(GoalType type) => type switch
    {
        GoalType.EmergencyFund => "Reserva de emergência",
        GoalType.Travel => "Viagem",
        GoalType.Vehicle => "Veículo",
        GoalType.Home => "Casa",
        GoalType.Education => "Educação",
        GoalType.Wedding => "Casamento",
        GoalType.Retirement => "Aposentadoria",
        _ => "Outra",
    };

    public static string Icon(GoalType type) => type switch
    {
        GoalType.EmergencyFund => "shield",
        GoalType.Retirement => "star",
        _ => "target",
    };

    public static string PaceName(GoalPace pace) => pace switch
    {
        GoalPace.OnTrack => "No ritmo",
        GoalPace.AtRisk => "Em risco",
        GoalPace.Late => "Atrasada",
        GoalPace.Achieved => "Atingida",
        GoalPace.Paused => "Pausada",
        GoalPace.Canceled => "Cancelada",
        _ => "Sem plano",
    };

    public static string PaceBadge(GoalPace pace) => pace switch
    {
        GoalPace.OnTrack or GoalPace.Achieved => "status-badge--ok",
        GoalPace.AtRisk => "status-badge--pending",
        GoalPace.Late => "status-badge--alert",
        _ => "status-badge--muted",
    };

    /// <summary>Cor do anel de progresso, legível nos dois temas.</summary>
    public static string PaceColor(GoalPace pace) => pace switch
    {
        GoalPace.OnTrack or GoalPace.Achieved => "#4fb07e",
        GoalPace.AtRisk => "#d9a23a",
        GoalPace.Late => "#e07a63",
        _ => "#8a9a96",
    };

    public static string MonthYear(DateOnly month)
    {
        var text = month.ToString("MMMM 'de' yyyy", PtBr);
        return char.ToUpper(text[0], PtBr) + text[1..];
    }

    public static string Percent(decimal fraction) => Math.Round(fraction * 100m, 0, MidpointRounding.AwayFromZero).ToString("0", PtBr) + "%";
}

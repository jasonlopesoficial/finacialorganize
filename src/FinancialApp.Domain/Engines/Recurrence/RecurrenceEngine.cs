namespace FinancialApp.Domain.Engines.Recurrence;

/// <summary>BR-REC-001/002. <c>Quarterly</c> = mensal com intervalo 3.</summary>
public enum RecurrenceFrequency
{
    Weekly = 1,
    Monthly = 2,
    Quarterly = 3,
    Yearly = 4,
    Custom = 5,
}

/// <summary>Unidade da frequência personalizada (a cada N dias, semanas ou meses).</summary>
public enum RecurrenceUnit
{
    Day = 1,
    Week = 2,
    Month = 3,
}

/// <summary>
/// Regra de recorrência. O dia âncora é o dia de <paramref name="StartDate"/>; fim opcional por data
/// <b>ou</b> por número de ocorrências.
/// </summary>
/// <param name="Frequency">Frequência.</param>
/// <param name="Interval">Intervalo (≥ 1): a cada N unidades.</param>
/// <param name="StartDate">Primeira ocorrência.</param>
/// <param name="EndDate">Última data possível (inclusive).</param>
/// <param name="MaxOccurrences">Total de ocorrências, contadas desde o início.</param>
/// <param name="CustomUnit">Unidade, obrigatória em <see cref="RecurrenceFrequency.Custom"/>.</param>
public sealed record RecurrenceRule(
    RecurrenceFrequency Frequency,
    int Interval,
    DateOnly StartDate,
    DateOnly? EndDate = null,
    int? MaxOccurrences = null,
    RecurrenceUnit? CustomUnit = null)
{
    public const int MaxInterval = 365;

    /// <summary>Motivo da invalidade, ou nulo se válida.</summary>
    public string? Validate()
    {
        if (Interval is < 1 or > MaxInterval)
        {
            return $"Intervalo de 1 a {MaxInterval}.";
        }

        if (!Enum.IsDefined(Frequency))
        {
            return "Frequência inválida.";
        }

        if (Frequency == RecurrenceFrequency.Custom && CustomUnit is null)
        {
            return "Escolha dias, semanas ou meses para a frequência personalizada.";
        }

        if (EndDate is not null && MaxOccurrences is not null)
        {
            return "Termine por data ou por número de ocorrências, não pelos dois.";
        }

        if (EndDate is { } end && end < StartDate)
        {
            return "A data final não pode ser antes do início.";
        }

        return MaxOccurrences is < 1 ? "Número de ocorrências deve ser pelo menos 1." : null;
    }
}

public sealed record RecurrenceInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    RecurrenceRule Rule,
    DateOnly WindowStart,
    DateOnly WindowEnd) : EngineInput(WorkspaceId, AsOf, Currency);

/// <param name="Index">Posição desde o início da regra (0 = primeira ocorrência).</param>
/// <param name="Date">Data da ocorrência.</param>
public sealed record Occurrence(int Index, DateOnly Date);

/// <summary>
/// Quando ocorrem as recorrências (docs/14 §2, BR-REC-001/002, BR-GEN-006). Cada ocorrência é calculada a partir
/// do <b>início</b>, nunca da anterior: dia 31 sem deriva (31/01 → 28/02 → 31/03), 29/02 volta em anos
/// bissextos. Devolve só as ocorrências dentro da janela, em ordem estritamente crescente.
/// </summary>
public sealed class RecurrenceEngine : IFinancialEngine<RecurrenceInput, IReadOnlyList<Occurrence>>
{
    /// <summary>Teto de segurança de iterações (ex.: diária por décadas).</summary>
    public const int MaxIterations = 20_000;

    public static readonly EngineVersion CurrentVersion = new("RecurrenceEngine", 1, 0);

    public EngineVersion Version => CurrentVersion;

    public EngineResult<IReadOnlyList<Occurrence>> Calculate(RecurrenceInput input)
    {
        var rule = input.Rule;
        if (rule.Validate() is { } problem)
        {
            throw new ArgumentException(problem, nameof(input));
        }

        var occurrences = new List<Occurrence>();
        var warnings = new List<EngineWarning>();
        for (var k = 0; ; k++)
        {
            if (rule.MaxOccurrences is { } max && k >= max)
            {
                break;
            }

            if (k >= MaxIterations)
            {
                warnings.Add(new EngineWarning("RECURRENCE_ITERATION_CAP", WarningSeverity.Attention, "Janela longa demais: cálculo interrompido no limite de segurança."));
                break;
            }

            var date = DateOf(rule, k);
            if (date > input.WindowEnd || (rule.EndDate is { } end && date > end))
            {
                break;
            }

            if (date >= input.WindowStart)
            {
                occurrences.Add(new Occurrence(k, date));
            }
        }

        var steps = new List<ExplanationStep>
        {
            new(1, "RECURRENCE_RULE", $"{Describe(rule)} a partir de {rule.StartDate:dd/MM/yyyy}", ExplanationOperator.Note, null),
            new(2, "RECURRENCE_COUNT", "Ocorrências na janela", ExplanationOperator.Equals, occurrences.Count),
        };
        return new EngineResult<IReadOnlyList<Occurrence>>(occurrences, CurrentVersion, new ExplanationTrace(steps), [], warnings);
    }

    /// <summary>Data da k-ésima ocorrência (k = 0 é o início). Meses curtos usam o último dia (BR-GEN-006).</summary>
    public static DateOnly DateOf(RecurrenceRule rule, int k) => (rule.Frequency, rule.CustomUnit) switch
    {
        (RecurrenceFrequency.Weekly, _) => rule.StartDate.AddDays(7 * rule.Interval * k),
        (RecurrenceFrequency.Monthly, _) => rule.StartDate.AddMonths(rule.Interval * k),
        (RecurrenceFrequency.Quarterly, _) => rule.StartDate.AddMonths(3 * rule.Interval * k),
        (RecurrenceFrequency.Yearly, _) => rule.StartDate.AddYears(rule.Interval * k),
        (RecurrenceFrequency.Custom, RecurrenceUnit.Day) => rule.StartDate.AddDays(rule.Interval * k),
        (RecurrenceFrequency.Custom, RecurrenceUnit.Week) => rule.StartDate.AddDays(7 * rule.Interval * k),
        (RecurrenceFrequency.Custom, RecurrenceUnit.Month) => rule.StartDate.AddMonths(rule.Interval * k),
        _ => throw new ArgumentOutOfRangeException(nameof(rule)),
    };

    /// <summary>Quantas ocorrências da regra acontecem antes de <paramref name="date"/> (para dividir uma série).</summary>
    public static int CountBefore(RecurrenceRule rule, DateOnly date)
    {
        var count = 0;
        while (count < MaxIterations && (rule.MaxOccurrences is not { } max || count < max) && DateOf(rule, count) < date)
        {
            count++;
        }

        return count;
    }

    public static string Describe(RecurrenceRule rule) => (rule.Frequency, rule.Interval, rule.CustomUnit) switch
    {
        (RecurrenceFrequency.Weekly, 1, _) => "Toda semana",
        (RecurrenceFrequency.Weekly, var n, _) => $"A cada {n} semanas",
        (RecurrenceFrequency.Monthly, 1, _) => $"Todo mês, dia {rule.StartDate.Day}",
        (RecurrenceFrequency.Monthly, var n, _) => $"A cada {n} meses, dia {rule.StartDate.Day}",
        (RecurrenceFrequency.Quarterly, _, _) => $"A cada 3 meses, dia {rule.StartDate.Day}",
        (RecurrenceFrequency.Yearly, 1, _) => $"Todo ano, em {rule.StartDate:dd/MM}",
        (RecurrenceFrequency.Yearly, var n, _) => $"A cada {n} anos, em {rule.StartDate:dd/MM}",
        (_, var n, RecurrenceUnit.Day) => n == 1 ? "Todo dia" : $"A cada {n} dias",
        (_, var n, RecurrenceUnit.Week) => n == 1 ? "Toda semana" : $"A cada {n} semanas",
        (_, var n, _) => n == 1 ? $"Todo mês, dia {rule.StartDate.Day}" : $"A cada {n} meses, dia {rule.StartDate.Day}",
    };
}

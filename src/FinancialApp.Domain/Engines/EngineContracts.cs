namespace FinancialApp.Domain.Engines;

/// <summary>
/// Contrato comum dos engines de cálculo (docs/14-financial-engine.md §3): funções puras e determinísticas, sem
/// banco nem relógio; entrada imutável; resultado com versão e trilha de explicação. A IA só explica estes
/// resultados, nunca calcula (CLAUDE.md §5).
/// </summary>
public interface IFinancialEngine<in TInput, TOutput>
    where TInput : EngineInput
{
    EngineVersion Version { get; }

    EngineResult<TOutput> Calculate(TInput input);
}

public abstract record EngineInput(Guid WorkspaceId, DateOnly AsOf, string Currency);

public sealed record EngineVersion(string Engine, int Major, int Minor)
{
    public override string ToString() => $"{Engine}/{Major}.{Minor}";
}

public sealed record EngineResult<T>(
    T Value,
    EngineVersion Version,
    ExplanationTrace Explanation,
    IReadOnlyList<Assumption> Assumptions,
    IReadOnlyList<EngineWarning> Warnings);

public sealed record Assumption(string Code, string Description, string? Value = null);

public sealed record EngineWarning(string Code, WarningSeverity Severity, string Message);

public enum WarningSeverity
{
    Info,
    Attention,
    Critical,
}

public sealed record ExplanationTrace(IReadOnlyList<ExplanationStep> Steps);

/// <param name="Code">Chave estável para localização e IA (ex.: <c>INSTALLMENT_BASE</c>).</param>
/// <param name="Label">Texto pt-BR padrão.</param>
/// <param name="Operator">Operação do passo.</param>
/// <param name="Order">Posição do passo na trilha.</param>
/// <param name="Amount">Valor do passo, quando houver.</param>
/// <param name="Reference">Origem do passo (id de transação, parcela etc.).</param>
public sealed record ExplanationStep(
    int Order,
    string Code,
    string Label,
    ExplanationOperator Operator,
    decimal? Amount,
    string? Reference = null);

public enum ExplanationOperator
{
    Start,
    Add,
    Subtract,
    Multiply,
    Divide,
    Equals,
    Note,
}

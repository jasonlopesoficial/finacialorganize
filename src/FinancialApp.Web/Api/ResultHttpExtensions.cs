using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api;

/// <summary>
/// Converte <see cref="Result"/> em respostas HTTP (ADR-012). Erros viram ProblemDetails (RFC 9457) com o
/// <c>code</c> estável do erro como extensão, para o cliente reagir sem depender do texto.
/// </summary>
public static class ResultHttpExtensions
{
    public const string ProblemTypeBase = "https://financialapp.dev/problems/";

    public static IResult ToHttpResult(this Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();

    public static IResult ToHttpResult<T>(this Result<T> result, Func<T, IResult>? onSuccess = null) =>
        result.IsSuccess ? onSuccess?.Invoke(result.Value) ?? TypedResults.Ok(result.Value) : result.Error.ToProblem();

    public static IResult ToProblem(this Error error)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = error.Code };

        if (error is ValidationError validation)
        {
            var errors = validation.Errors
                .GroupBy(e => e.Field)
                .ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray());
            return TypedResults.ValidationProblem(
                errors,
                detail: error.Message,
                type: ProblemTypeBase + "validation",
                title: "Dados inválidos",
                extensions: extensions);
        }

        var (status, title) = error.Type switch
        {
            ErrorType.NotFound => (StatusCodes.Status404NotFound, "Recurso não encontrado"),
            ErrorType.Conflict => (StatusCodes.Status409Conflict, "Conflito"),
            ErrorType.Forbidden => (StatusCodes.Status403Forbidden, "Acesso negado"),
            ErrorType.Unauthorized => (StatusCodes.Status401Unauthorized, "Não autenticado"),
            ErrorType.Validation => (StatusCodes.Status400BadRequest, "Dados inválidos"),
            _ => (StatusCodes.Status500InternalServerError, "Erro inesperado"),
        };

        // Falhas genéricas não expõem a mensagem interna ao cliente.
        var detail = error.Type == ErrorType.Failure ? "Não foi possível concluir a operação." : error.Message;

        return TypedResults.Problem(
            detail: detail,
            statusCode: status,
            title: title,
            type: ProblemTypeBase + ToKebab(error.Type.ToString()),
            extensions: extensions);
    }

    private static string ToKebab(string value) =>
        string.Concat(value.Select((c, i) => i > 0 && char.IsUpper(c) ? "-" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

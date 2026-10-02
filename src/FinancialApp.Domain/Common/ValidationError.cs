namespace FinancialApp.Domain.Common;

public sealed record FieldError(string Field, string Code, string Message);

/// <summary>Erro de validação com a lista de campos inválidos (mapeado para ProblemDetails 400).</summary>
public sealed record ValidationError(IReadOnlyList<FieldError> Errors)
    : Error("Validation.Failed", "Um ou mais campos são inválidos.", ErrorType.Validation);

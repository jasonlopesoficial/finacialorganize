using FinancialApp.Domain.Common;
using FinancialApp.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FinancialApp.UnitTests.Web;

public sealed class ResultHttpExtensionsTests
{
    [Theory]
    [InlineData(ErrorType.NotFound, StatusCodes.Status404NotFound, "not-found")]
    [InlineData(ErrorType.Conflict, StatusCodes.Status409Conflict, "conflict")]
    [InlineData(ErrorType.Forbidden, StatusCodes.Status403Forbidden, "forbidden")]
    [InlineData(ErrorType.Unauthorized, StatusCodes.Status401Unauthorized, "unauthorized")]
    [InlineData(ErrorType.Validation, StatusCodes.Status400BadRequest, "validation")]
    [InlineData(ErrorType.Failure, StatusCodes.Status500InternalServerError, "failure")]
    public void Each_error_type_maps_to_its_status_and_problem_type(ErrorType type, int status, string slug)
    {
        var result = Result.Failure(new Error("Sample.Code", "Mensagem", type)).ToHttpResult();

        var problem = result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails;
        problem.Status.ShouldBe(status);
        problem.Type.ShouldBe(ResultHttpExtensions.ProblemTypeBase + slug);
        problem.Extensions["code"].ShouldBe("Sample.Code");
    }

    [Fact]
    public void Failure_details_are_not_exposed_to_clients()
    {
        var result = Result.Failure(Error.Failure("Db.Timeout", "Connection string X falhou")).ToHttpResult();

        result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe("Não foi possível concluir a operação.");
    }

    [Fact]
    public void Validation_error_lists_fields()
    {
        var error = new ValidationError([
            new FieldError("Amount", "GreaterThan", "O valor deve ser maior que zero."),
            new FieldError("Name", "NotEmpty", "Informe o nome."),
        ]);

        var problem = Result.Failure(error).ToHttpResult().ShouldBeOfType<ValidationProblem>().ProblemDetails;

        problem.Status.ShouldBe(StatusCodes.Status400BadRequest);
        problem.Errors.Keys.ShouldBe(["Amount", "Name"], ignoreOrder: true);
    }

    [Fact]
    public void Success_without_value_is_no_content_and_with_value_is_ok()
    {
        Result.Success().ToHttpResult().ShouldBeOfType<NoContent>();
        Result.Success(42).ToHttpResult().ShouldBeOfType<Ok<int>>().Value.ShouldBe(42);
    }

    [Fact]
    public void Custom_success_result_is_honored() =>
        Result.Success(7).ToHttpResult(v => TypedResults.Created($"/x/{v}", v)).ShouldBeOfType<Created<int>>();

}

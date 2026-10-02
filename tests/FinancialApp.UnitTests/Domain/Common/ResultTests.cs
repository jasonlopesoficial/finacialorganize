using FinancialApp.Domain.Common;

namespace FinancialApp.UnitTests.Domain.Common;

public sealed class ResultTests
{
    private static readonly Error NotFound = Error.NotFound("Account.NotFound", "Conta não encontrada.");

    [Fact]
    public void Success_has_no_error()
    {
        var result = Result.Success();

        result.IsSuccess.ShouldBeTrue();
        result.Error.ShouldBe(Error.None);
    }

    [Fact]
    public void Failure_exposes_typed_error()
    {
        Result result = NotFound;

        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.NotFound);
        result.Error.Code.ShouldBe("Account.NotFound");
    }

    [Fact]
    public void Generic_result_converts_implicitly_from_value_and_error()
    {
        Result<int> ok = 42;
        Result<int> fail = NotFound;

        ok.Value.ShouldBe(42);
        fail.IsFailure.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => fail.Value);
    }

    [Fact]
    public void Failure_requires_an_error() =>
        Should.Throw<ArgumentException>(() => Result.Failure(Error.None));
}

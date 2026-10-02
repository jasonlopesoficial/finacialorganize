using FinancialApp.Application;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.UnitTests.Application.Common;

public sealed class ValidationDecoratorTests
{
    [Fact]
    public async Task Valid_command_reaches_handler()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateSample, Result<Guid>>>();

        var result = await handler.Handle(new CreateSample("Conta corrente", 10m), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        provider.GetRequiredService<CallCounter>().Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Invalid_command_returns_validation_error_without_calling_handler()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateSample, Result<Guid>>>();

        var result = await handler.Handle(new CreateSample("", -1m), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.Validation);
        var validation = result.Error.ShouldBeOfType<ValidationError>();
        validation.Errors.Select(e => e.Field).ShouldBe(["Name", "Amount"], ignoreOrder: true);
        provider.GetRequiredService<CallCounter>().Calls.ShouldBe(0);
    }

    [Fact]
    public async Task Query_handlers_are_decorated_too()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetSample, Result>>();

        var result = await handler.Handle(new GetSample(Guid.Empty), TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ValidationError>();
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<CallCounter>();
        services.AddApplication(typeof(ValidationDecoratorTests).Assembly);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    public sealed class CallCounter
    {
        public int Calls { get; set; }
    }

    public sealed record CreateSample(string Name, decimal Amount) : ICommand<Result<Guid>>;

    public sealed class CreateSampleValidator : AbstractValidator<CreateSample>
    {
        public CreateSampleValidator()
        {
            RuleFor(x => x.Name).NotEmpty();
            RuleFor(x => x.Amount).GreaterThan(0);
        }
    }

    public sealed class CreateSampleHandler(CallCounter counter) : ICommandHandler<CreateSample, Result<Guid>>
    {
        public Task<Result<Guid>> Handle(CreateSample command, CancellationToken cancellationToken)
        {
            counter.Calls++;
            return Task.FromResult<Result<Guid>>(Guid.CreateVersion7());
        }
    }

    public sealed record GetSample(Guid Id) : IQuery<Result>;

    public sealed class GetSampleValidator : AbstractValidator<GetSample>
    {
        public GetSampleValidator() => RuleFor(x => x.Id).NotEmpty();
    }

    public sealed class GetSampleHandler : IQueryHandler<GetSample, Result>
    {
        public Task<Result> Handle(GetSample query, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
    }
}

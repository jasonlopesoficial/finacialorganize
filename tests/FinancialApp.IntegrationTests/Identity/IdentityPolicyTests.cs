using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.IntegrationTests.Identity;

public sealed class IdentityPolicyTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Runtime_model_matches_migrations()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        context.Database.HasPendingModelChanges().ShouldBeFalse();
        context.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)).ShouldNotBeNull();
        (await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("curta-123", nameof(IdentityErrorDescriber.PasswordTooShort))]
    [InlineData("abababababab", nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars))]
    [InlineData("123456789012", CommonPasswordValidator.CommonPasswordCode)]
    [InlineData("maria.silva-2026!", CommonPasswordValidator.ContainsEmailCode)]
    public async Task Weak_passwords_are_rejected_with_portuguese_messages(string password, string expectedCode)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var result = await users.CreateAsync(NewUser("maria.silva@exemplo.com"), password);

        result.Succeeded.ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe(expectedCode);
        error.Description.ShouldNotContain("Password", Case.Sensitive);
    }

    [Fact]
    public async Task Strong_password_creates_unconfirmed_user_in_identity_schema()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = NewUser("joao@exemplo.com");

        (await users.CreateAsync(user, "cavalo bateria grampo correto")).Succeeded.ShouldBeTrue();

        (await users.IsEmailConfirmedAsync(user)).ShouldBeFalse();
        user.Id.Version.ShouldBe(7);
        await using var context = db.CreateContext();
        (await context.Users.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task Five_failures_lock_the_account_for_fifteen_minutes()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = NewUser("ana@exemplo.com");
        await users.CreateAsync(user, "cavalo bateria grampo correto");

        for (var i = 0; i < 5; i++)
        {
            await users.AccessFailedAsync(user);
        }

        (await users.IsLockedOutAsync(user)).ShouldBeTrue();
        var lockoutEnd = await users.GetLockoutEndDateAsync(user);
        lockoutEnd.ShouldNotBeNull();
        (lockoutEnd.Value - DateTimeOffset.UtcNow).TotalMinutes.ShouldBeInRange(14, 15.1);
    }

    [Fact]
    public async Task Duplicate_email_is_rejected()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await users.CreateAsync(NewUser("dup@exemplo.com"), "cavalo bateria grampo correto");

        var result = await users.CreateAsync(NewUser("DUP@exemplo.com"), "outra frase longa segura");

        result.Errors.Select(e => e.Code).ShouldContain(nameof(IdentityErrorDescriber.DuplicateEmail));
    }

    private static ApplicationUser NewUser(string email) => new() { UserName = email, Email = email, FullName = "Teste" };
}

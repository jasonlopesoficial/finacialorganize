using FinancialApp.Infrastructure.Auditing;

namespace FinancialApp.UnitTests.Infrastructure;

public sealed class AuditSanitizerTests
{
    [Theory]
    [InlineData("password")]
    [InlineData("NewPassword")]
    [InlineData("resetToken")]
    [InlineData("recoveryCode")]
    [InlineData("cardNumber")]
    [InlineData("cvv")]
    public void Sensitive_keys_are_redacted(string key) =>
        AuditSanitizer.Sanitize(new Dictionary<string, string> { [key] = "valor" })[key].ShouldBe(AuditSanitizer.Redacted);

    [Fact]
    public void Regular_keys_are_kept() =>
        AuditSanitizer.Sanitize(new Dictionary<string, string> { ["reason"] = "lockout" })["reason"].ShouldBe("lockout");
}

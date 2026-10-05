using FinancialApp.Application.Common.Abstractions;
using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Infrastructure.Identity;

internal sealed class PasswordVerifier(UserManager<ApplicationUser> users) : IPasswordVerifier
{
    public async Task<bool> VerifyAsync(Guid userId, string password, CancellationToken cancellationToken) =>
        await users.FindByIdAsync(userId.ToString()) is { } user && await users.CheckPasswordAsync(user, password);
}

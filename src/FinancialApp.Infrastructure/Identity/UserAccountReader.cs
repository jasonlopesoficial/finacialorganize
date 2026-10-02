using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Identity;

internal sealed class UserAccountReader(AppDbContext db) : IUserAccountReader
{
    public Task<UserAccountInfo?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.Where(u => u.Id == userId)
            .Select(u => new UserAccountInfo(u.Id, u.Email!, u.EmailConfirmed, u.FullName))
            .SingleOrDefaultAsync(cancellationToken);
}

using FinancialApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Identity;

/// <summary>Tabelas do Identity no schema <c>identity</c> (docs/09-database-design.md §2), em snake_case.</summary>
internal static class IdentityModelConfiguration
{
    public static void ConfigureIdentitySchema(this ModelBuilder builder)
    {
        builder.Entity<ApplicationUser>(user =>
        {
            user.ToTable("users", Schemas.Identity);
            user.Property(u => u.FullName).HasMaxLength(ApplicationUser.FullNameMaxLength);
            user.Property(u => u.ThemePreference).HasMaxLength(ApplicationUser.ThemePreferenceMaxLength);
        });
        builder.Entity<IdentityRole<Guid>>().ToTable("roles", Schemas.Identity);
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles", Schemas.Identity);
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims", Schemas.Identity);
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins", Schemas.Identity);
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims", Schemas.Identity);
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens", Schemas.Identity);
        builder.Entity<IdentityUserPasskey<Guid>>().ToTable("user_passkeys", Schemas.Identity);
    }
}

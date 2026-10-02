using Microsoft.AspNetCore.Components;

namespace FinancialApp.Web.Identity;

/// <summary>Monta os links absolutos dos e-mails de conta a partir da URL base da requisição.</summary>
public static class AccountLinks
{
    public static RegistrationLinks For(NavigationManager navigation) => new(
        (userId, code) => navigation.GetUriWithQueryParameters(
            navigation.ToAbsoluteUri("Account/ConfirmEmail").AbsoluteUri,
            new Dictionary<string, object?> { ["userId"] = userId, ["code"] = code }),
        navigation.ToAbsoluteUri("Account/Login").AbsoluteUri,
        navigation.ToAbsoluteUri("Account/ForgotPassword").AbsoluteUri);
}

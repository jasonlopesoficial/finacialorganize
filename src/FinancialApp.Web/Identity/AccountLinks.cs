using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;

namespace FinancialApp.Web.Identity;

/// <summary>Monta os links absolutos dos e-mails de conta a partir da URL pública configurada (<see cref="AppUrlOptions"/>).</summary>
public sealed class AccountLinks(IOptions<AppUrlOptions> options, NavigationManager navigation)
{
    /// <summary>Base pública; em Development/Testing sem configuração, cai na base da requisição.</summary>
    public Uri BaseUri => new(
        string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl) ? navigation.BaseUri : options.Value.PublicBaseUrl.TrimEnd('/') + "/");

    public string Absolute(string relativePath) => new Uri(BaseUri, relativePath).AbsoluteUri;

    public string WithQuery(string relativePath, IReadOnlyDictionary<string, object?> query) =>
        navigation.GetUriWithQueryParameters(Absolute(relativePath), query);

    public RegistrationLinks ForRegistration() => new(
        (userId, code) => WithQuery("Account/ConfirmEmail", new Dictionary<string, object?> { ["userId"] = userId, ["code"] = code }),
        Absolute("Account/Login"),
        Absolute("Account/ForgotPassword"));
}

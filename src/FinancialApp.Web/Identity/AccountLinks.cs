using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace FinancialApp.Web.Identity;

/// <summary>
/// Monta links absolutos para e-mails. Base: <see cref="AppUrlOptions.PublicBaseUrl"/> (obrigatória fora de
/// Development); sem ela, a requisição HTTP atual ou, em circuito Blazor, a navegação. Nunca o cabeçalho Host em produção.
/// </summary>
public sealed class AccountLinks(IOptions<AppUrlOptions> options, IHttpContextAccessor httpContextAccessor, IServiceProvider services)
{
    public Uri BaseUri => new(ResolveBase().TrimEnd('/') + "/");

    public string Absolute(string relativePath) => new Uri(BaseUri, relativePath).AbsoluteUri;

    public string WithQuery(string relativePath, IReadOnlyDictionary<string, object?> query) =>
        QueryHelpers.AddQueryString(
            Absolute(relativePath),
            query.Where(kv => kv.Value is not null).Select(kv => new KeyValuePair<string, string?>(kv.Key, Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture))));

    public RegistrationLinks ForRegistration() => new(
        (userId, code) => WithQuery("Account/ConfirmEmail", new Dictionary<string, object?> { ["userId"] = userId, ["code"] = code }),
        Absolute("Account/Login"),
        Absolute("Account/ForgotPassword"));

    private string ResolveBase()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl))
        {
            return options.Value.PublicBaseUrl;
        }

        if (httpContextAccessor.HttpContext?.Request is { } request)
        {
            return $"{request.Scheme}://{request.Host}{request.PathBase}";
        }

        // Circuito interativo: só aqui o NavigationManager está inicializado.
        return services.GetRequiredService<NavigationManager>().BaseUri;
    }
}

using Microsoft.AspNetCore.Components;

namespace FinancialApp.Web.Components.Account;

/// <summary>
/// Redirecionamentos das páginas de conta (Static SSR), baseado no template oficial. Mensagens de status passam por
/// cookie de vida curta; só URLs relativas são aceitas (evita open redirect).
/// </summary>
public sealed class IdentityRedirectManager(NavigationManager navigationManager)
{
    public const string StatusCookieName = "fa.status";
    private const string ErrorPrefix = "e|";
    private const string SuccessPrefix = "s|";

    private static readonly CookieBuilder StatusCookieBuilder = new()
    {
        SameSite = SameSiteMode.Strict,
        HttpOnly = true,
        IsEssential = true,
        MaxAge = TimeSpan.FromSeconds(5),
    };

    public void RedirectTo(string? uri) => navigationManager.NavigateTo(ToSafeRelative(uri));

    /// <summary>
    /// Só destinos internos: URL absoluta de outro host, "//host" ou "\\host" viram a página inicial
    /// (proteção contra open redirect em <c>returnUrl</c>).
    /// </summary>
    public string ToSafeRelative(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return string.Empty;
        }

        if (Uri.IsWellFormedUriString(uri, UriKind.Relative))
        {
            var trimmed = uri.TrimStart();
            return trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("\\", StringComparison.Ordinal) || trimmed.StartsWith("/\\", StringComparison.Ordinal)
                ? string.Empty
                : trimmed.TrimStart('/');
        }

        var absolute = navigationManager.ToAbsoluteUri(uri);
        var baseUri = new Uri(navigationManager.BaseUri);
        return Uri.Compare(absolute, baseUri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            ? navigationManager.ToBaseRelativePath(absolute.AbsoluteUri)
            : string.Empty;
    }

    public void RedirectTo(string uri, Dictionary<string, object?> queryParameters)
    {
        var uriWithoutQuery = navigationManager.ToAbsoluteUri(uri).GetLeftPart(UriPartial.Path);
        RedirectTo(navigationManager.GetUriWithQueryParameters(uriWithoutQuery, queryParameters));
    }

    public void RedirectToWithStatus(string uri, StatusMessageContent status, HttpContext context)
    {
        context.Response.Cookies.Append(StatusCookieName, Encode(status), StatusCookieBuilder.Build(context));
        RedirectTo(uri);
    }

    public void RedirectToCurrentPageWithStatus(StatusMessageContent status, HttpContext context) =>
        RedirectToWithStatus(navigationManager.ToAbsoluteUri(navigationManager.Uri).GetLeftPart(UriPartial.Path), status, context);

    internal static string Encode(StatusMessageContent status) => (status.IsError ? ErrorPrefix : SuccessPrefix) + status.Text;

    internal static StatusMessageContent? Decode(string? value) => value switch
    {
        null or "" => null,
        _ when value.StartsWith(ErrorPrefix, StringComparison.Ordinal) => StatusMessageContent.Error(value[ErrorPrefix.Length..]),
        _ when value.StartsWith(SuccessPrefix, StringComparison.Ordinal) => StatusMessageContent.Success(value[SuccessPrefix.Length..]),
        _ => null,
    };
}

public sealed record StatusMessageContent(string Text, bool IsError)
{
    public static StatusMessageContent Success(string text) => new(text, false);

    public static StatusMessageContent Error(string text) => new(text, true);
}

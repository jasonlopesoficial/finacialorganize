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

    public void RedirectTo(string? uri)
    {
        uri ??= string.Empty;
        if (!Uri.IsWellFormedUriString(uri, UriKind.Relative))
        {
            uri = navigationManager.ToBaseRelativePath(uri);
        }

        navigationManager.NavigateTo(uri);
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

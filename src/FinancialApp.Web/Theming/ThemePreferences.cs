using FinancialApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Web.Theming;

/// <summary>
/// Tema da interface: escuro "sálvia" por padrão, claro opcional. A escolha fica na conta (todos os aparelhos) e é
/// espelhada num cookie, lido na renderização do servidor — nunca pela preferência do sistema operacional.
/// </summary>
public static class ThemePreferences
{
    public const string CookieName = "fa-theme";
    public const string Dark = "dark";
    public const string Light = "light";

    public static string Resolve(HttpContext? context) =>
        (context?.Items[CookieName] as string ?? context?.Request.Cookies[CookieName]) == Light ? Light : Dark;

    public static string Normalize(string? value) => value == Light ? Light : Dark;

    public static void WriteCookie(HttpResponse response, string theme) =>
        response.Cookies.Append(CookieName, Normalize(theme), new CookieOptions
        {
            MaxAge = TimeSpan.FromDays(365),
            HttpOnly = true,
            Secure = response.HttpContext.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
        });

    /// <summary>Primeiro acesso logado num aparelho sem o cookie: traz o tema salvo na conta.</summary>
    public static IApplicationBuilder UseThemePreference(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.User.Identity?.IsAuthenticated == true && !context.Request.Cookies.ContainsKey(CookieName))
            {
                var users = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await users.GetUserAsync(context.User);
                if (user is not null)
                {
                    var theme = Normalize(user.ThemePreference);
                    WriteCookie(context.Response, theme);
                    context.Items[CookieName] = theme; // já vale nesta requisição

                }
            }

            await next();
        });

    /// <summary><c>POST /preferencias/tema</c>: grava na conta (se logado) e no cookie, e volta para a página.</summary>
    public static IEndpointRouteBuilder MapThemePreference(this IEndpointRouteBuilder app)
    {
        app.MapPost("/preferencias/tema", async (HttpContext context, UserManager<ApplicationUser> users, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return Results.BadRequest();
            }

            var form = await context.Request.ReadFormAsync();
            // "toggle" inverte o tema vigente (o botão não precisa saber qual é).
            var requested = form["theme"].ToString();
            var theme = requested == "toggle" ? (Resolve(context) == Dark ? Light : Dark) : Normalize(requested);
            WriteCookie(context.Response, theme);
            if (context.User.Identity?.IsAuthenticated == true && await users.GetUserAsync(context.User) is { } user)
            {
                user.ThemePreference = theme;
                await users.UpdateAsync(user);
            }

            var returnUrl = form["returnUrl"].ToString();
            return Results.LocalRedirect(string.IsNullOrWhiteSpace(returnUrl) || !returnUrl.StartsWith('/') || returnUrl.StartsWith("//", StringComparison.Ordinal) ? "/inicio" : returnUrl);
        });
        return app;
    }
}

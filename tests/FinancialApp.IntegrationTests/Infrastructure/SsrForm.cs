using System.Net;
using System.Text.RegularExpressions;

namespace FinancialApp.IntegrationTests.Infrastructure;

/// <summary>
/// Envia formulários de páginas Static SSR como um navegador: lê o token antiforgery da página (o cookie fica no
/// HttpClient) e posta os campos com os nomes gerados pelo Blazor (<c>Input.Campo</c> e <c>_handler</c>).
/// </summary>
public static partial class SsrForm
{
    public static async Task<HttpResponseMessage> PostAsync(
        HttpClient client,
        string path,
        string handler,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken ct)
    {
        var page = await client.GetStringAsync(new Uri(path, UriKind.Relative), ct);
        var token = AntiforgeryToken().Match(page).Groups[1].Value;
        if (string.IsNullOrEmpty(token))
        {
            throw new InvalidOperationException($"Token antiforgery não encontrado em {path}.");
        }

        var form = new Dictionary<string, string>(fields)
        {
            ["_handler"] = handler,
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token),
        };

        using var content = new FormUrlEncodedContent(form);
        return await client.PostAsync(new Uri(path, UriKind.Relative), content, ct);
    }

    public static async Task<string> ReadHtmlAsync(HttpResponseMessage response, CancellationToken ct) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(ct));

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}

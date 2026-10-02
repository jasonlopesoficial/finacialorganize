using System.Text;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Web.Email.Templates;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace FinancialApp.Web.Email;

/// <summary>Conteúdo de um e-mail transacional. A versão em texto é gerada dos mesmos dados.</summary>
public sealed record EmailContent(
    string Subject,
    string Preheader,
    string Heading,
    IReadOnlyList<string> Paragraphs,
    string? ActionText = null,
    string? ActionUrl = null,
    string? Footnote = null);

/// <summary>Renderiza templates Razor para HTML com o <see cref="HtmlRenderer"/> do Blazor.</summary>
public sealed class EmailRenderer(IServiceProvider services, ILoggerFactory loggerFactory)
{
    public async Task<EmailMessage> RenderAsync(string to, EmailContent content)
    {
        await using var renderer = new HtmlRenderer(services, loggerFactory);
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ActionEmail.Content)] = content });
            var output = await renderer.RenderComponentAsync<ActionEmail>(parameters);
            return output.ToHtmlString();
        });

        return new EmailMessage(to, content.Subject, html, ToText(content));
    }

    private static string ToText(EmailContent content)
    {
        var text = new StringBuilder();
        text.AppendLine(content.Heading).AppendLine();
        foreach (var paragraph in content.Paragraphs)
        {
            text.AppendLine(paragraph).AppendLine();
        }

        if (content.ActionUrl is not null)
        {
            text.AppendLine($"{content.ActionText}: {content.ActionUrl}").AppendLine();
        }

        if (content.Footnote is not null)
        {
            text.AppendLine(content.Footnote).AppendLine();
        }

        text.AppendLine("Mensagem automática. Não responda este e-mail.");
        return text.ToString();
    }
}

using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Privacy;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.IntegrationTests.Infrastructure;

public static class TestAccounts
{
    public const string Password = "cavalo bateria grampo correto";

    /// <summary>
    /// Usuário pronto para login: e-mail confirmado (opcional), documentos legais vigentes aceitos e, por padrão, um
    /// workspace individual (sem ele o app leva ao onboarding).
    /// </summary>
    public static async Task<ApplicationUser> CreateAsync(FinancialAppFactory factory, string email, bool confirmed = true, bool withWorkspace = true)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Pessoa Teste", EmailConfirmed = confirmed };
        var created = await users.CreateAsync(user, Password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        var accept = scope.ServiceProvider.GetRequiredService<ICommandHandler<AcceptLegalDocumentsCommand, Result>>();
        await accept.Handle(new AcceptLegalDocumentsCommand(user.Id, LegalDocumentsOptions.Required), CancellationToken.None);

        if (withWorkspace)
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var workspace = Workspace.Create("Finanças pessoais", WorkspaceType.Individual, user.Id, user.FullName, DateTimeOffset.UtcNow).Value;
            db.Add(workspace);
            db.Add(TestWorkspaces.TrialFor(workspace.Id, user.Id));
            await db.SaveChangesAsync();
        }

        return user;
    }

    public static HttpClient Client(FinancialAppFactory factory) => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost/"),
    });

    public static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password, string? returnUrl = null) =>
        SsrForm.PostAsync(
            client,
            returnUrl is null ? "Account/Login" : $"Account/Login?returnUrl={Uri.EscapeDataString(returnUrl)}",
            "login",
            new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = password },
            CancellationToken.None);
}

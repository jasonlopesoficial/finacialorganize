using FinancialApp.Web.Theming;
using System.Globalization;
using FinancialApp.Application;
using FinancialApp.Infrastructure;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.Web.Api;
using FinancialApp.Web.Api.V1;
using FinancialApp.Web.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Web.Components;
using FinancialApp.Web.Email;
using FinancialApp.Web.Identity;
using FinancialApp.Web.Jobs;
using FinancialApp.Web.Observability;
using FinancialApp.Web.Security;
using FinancialApp.Web.Tenancy;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Syncfusion.Blazor;

var builder = WebApplication.CreateBuilder(args);

builder.AddObservability();
builder.AddSecurity();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi();
builder.Services.AddHttpContextAccessor();
builder.Services.Replace(ServiceDescriptor.Scoped<IRequestContext, HttpRequestContext>());
builder.AddJobs();
builder.AddAppIdentity();
builder.Services.AddScoped<EmailRenderer>();
builder.Services.AddScoped<AccountEmails>();
builder.Services.AddScoped<RegistrationService>();
builder.Services.AddScoped<LoginService>();
builder.Services.AddScoped<PasswordRecoveryService>();
builder.Services.AddScoped<TwoFactorService>();
builder.Services.AddPlatformStaffPolicy();
builder.Services.AddScoped<AccountSettingsService>();
builder.Services.AddScoped<CurrentWorkspace>();
builder.Services.AddScoped<WorkspaceSelector>();
builder.Services.AddScoped<FinancialApp.Application.Workspaces.IInvitationNotifier, InvitationNotifier>();
builder.Services.AddScoped<FinancialApp.Application.Billing.IBillingNotifier, BillingEmails>();
builder.Services.AddScoped<FinancialApp.Application.Notifications.IAlertEmailNotifier, FinancialApp.Web.Notifications.AlertEmails>();
builder.Services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, TenantCircuitHandler>());
builder.Services.AddScoped<FinancialApp.Web.Components.Account.IdentityRedirectManager>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddSyncfusionBlazor();
builder.Services.AddScoped<FinancialApp.Web.Components.DesignSystem.ToastService>();
builder.Services.AddSingleton(typeof(Syncfusion.Blazor.ISyncfusionStringLocalizer), typeof(FinancialApp.Web.Resources.Syncfusion.SyncfusionLocalizer));

var app = builder.Build();

// Conveniência de desenvolvimento: aplica migrations ao subir. Em Staging/Production as migrations são um passo
// separado do deploy (docs/24-deployment.md), nunca automático.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

// Papéis da plataforma por configuração (FIN-087): só concede, nunca retira.
{
    await FinancialApp.Web.Identity.PlatformStaff.GrantConfiguredRolesAsync(app.Services, app.Configuration);
}

// Licença por variável de ambiente (nunca no repositório). Produção depende da decisão D3 (ADR-004).
var syncfusionLicense = app.Configuration["SYNCFUSION_LICENSE_KEY"];
if (!string.IsNullOrWhiteSpace(syncfusionLicense))
{
    Syncfusion.Licensing.SyncfusionLicenseProvider.RegisterLicense(syncfusionLicense);
}

// Primeiro de tudo: com proxy configurado (Proxy:KnownNetworks), IP e esquema reais valem para o resto do pipeline.
if (!string.IsNullOrWhiteSpace(app.Configuration["Proxy:KnownNetworks"]))
{
    app.UseForwardedHeaders();
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSecurityHeaders();

var ptBr = new CultureInfo("pt-BR");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(ptBr),
    SupportedCultures = [ptBr],
    SupportedUICultures = [ptBr],
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseErrorHandlingPerArea();
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseThemePreference();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapHealthEndpoints();
// LGPD (FIN-092): download do arquivo exportado, só para o próprio titular logado e com o token do e-mail.
app.MapGet("/privacy/exports/{exportId:guid}", async (Guid exportId, string? token, System.Security.Claims.ClaimsPrincipal principal,
        Microsoft.AspNetCore.Identity.UserManager<FinancialApp.Infrastructure.Identity.ApplicationUser> users,
        FinancialApp.Infrastructure.Privacy.PrivacyService privacy, CancellationToken ct) =>
    {
        if (!Guid.TryParse(users.GetUserId(principal), out var userId))
        {
            return Results.Unauthorized();
        }

        var file = await privacy.DownloadExportAsync(userId, exportId, token, ct);
        return file.IsSuccess
            ? Results.File(file.Value, "application/zip", "meus-dados.zip")
            : Results.NotFound(file.Error.Message);
    })
    .RequireAuthorization()
    .ExcludeFromDescription();

app.MapApi().MapTenancyEndpoints().MapAccountsEndpoints().MapCategoriesEndpoints().MapTransactionsEndpoints().MapCardsEndpoints().MapRecurringEndpoints().MapBudgetsEndpoints().MapDashboardEndpoints().MapCashFlowEndpoints().MapHealthEndpoints().MapGoalsEndpoints().MapWealthEndpoints().MapRecoveryEndpoints().MapSimulationEndpoints().MapInsightEndpoints().MapReportEndpoints().MapDebtsEndpoints().MapOnboardingEndpoints().MapImportsEndpoints().MapFamilyEndpoints();
app.MapPaymentWebhooks();
app.MapThemePreference();
app.MapJobs();
app.MapStaticAssets();
app.MapAccountEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

await app.RunAsync();

/// <summary>Exposto para testes (WebApplicationFactory e testes de arquitetura).</summary>
public partial class Program;

using System.Globalization;
using FinancialApp.Application;
using FinancialApp.Infrastructure;
using FinancialApp.Web.Api;
using FinancialApp.Web.Components;
using FinancialApp.Web.Jobs;
using FinancialApp.Web.Observability;
using FinancialApp.Web.Security;
using Microsoft.AspNetCore.Localization;
using Syncfusion.Blazor;

var builder = WebApplication.CreateBuilder(args);

builder.AddObservability();
builder.AddSecurity();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi();
builder.AddJobs();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddSyncfusionBlazor();

var app = builder.Build();

// Licença por variável de ambiente (nunca no repositório). Produção depende da decisão D3 (ADR-004).
var syncfusionLicense = app.Configuration["SYNCFUSION_LICENSE_KEY"];
if (!string.IsNullOrWhiteSpace(syncfusionLicense))
{
    Syncfusion.Licensing.SyncfusionLicenseProvider.RegisterLicense(syncfusionLicense);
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

app.UseRateLimiter();
app.UseAntiforgery();

app.MapHealthEndpoints();
app.MapApi();
app.MapJobs();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

/// <summary>Exposto para testes (WebApplicationFactory e testes de arquitetura).</summary>
public partial class Program;

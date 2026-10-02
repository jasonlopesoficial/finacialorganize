using System.Globalization;
using FinancialApp.Application;
using FinancialApp.Infrastructure;
using FinancialApp.Web.Components;
using FinancialApp.Web.Observability;
using Microsoft.AspNetCore.Localization;
using Syncfusion.Blazor;

var builder = WebApplication.CreateBuilder(args);

builder.AddObservability();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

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

var ptBr = new CultureInfo("pt-BR");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(ptBr),
    SupportedCultures = [ptBr],
    SupportedUICultures = [ptBr],
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapHealthEndpoints();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

/// <summary>Exposto para testes (WebApplicationFactory e testes de arquitetura).</summary>
public partial class Program;

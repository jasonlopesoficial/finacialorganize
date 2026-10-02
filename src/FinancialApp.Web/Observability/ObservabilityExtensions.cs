using FinancialApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace FinancialApp.Web.Observability;

public static class ObservabilityExtensions
{
    private const string ReadyTag = "ready";

    /// <summary>
    /// OpenTelemetry (traces, métricas, logs). O exportador OTLP só é ligado quando
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> está configurado, mantendo o ambiente local sem dependências.
    /// Corpos de requisição nunca são capturados (dados financeiros/sensíveis).
    /// </summary>
    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder)
    {
        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? "financialapp-web";
        var otlpEnabled = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithTracing(t => t
                .AddAspNetCoreInstrumentation(o => o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                .AddNpgsql())
            .WithMetrics(m => m
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddNpgsqlInstrumentation());

        builder.Logging.AddOpenTelemetry(o =>
        {
            o.IncludeScopes = true;
            o.IncludeFormattedMessage = true;
        });

        if (otlpEnabled)
        {
            otel.UseOtlpExporter();
        }

        builder.Services.AddHealthChecks()
            .AddDbContextCheck<AppDbContext>("postgresql", tags: [ReadyTag]);

        return builder;
    }

    /// <summary>
    /// <c>/health/live</c>: processo responde (sem dependências). <c>/health/ready</c>: dependências prontas
    /// (PostgreSQL). Respostas só com o status agregado, sem detalhes internos.
    /// </summary>
    public static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).DisableHttpMetrics();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadyTag),
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status200OK,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
            },
        }).DisableHttpMetrics();

        return app;
    }
}

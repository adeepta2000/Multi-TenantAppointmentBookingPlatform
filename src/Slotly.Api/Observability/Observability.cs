using System.Diagnostics;
using Serilog;
using Serilog.Extensions.Hosting;
using Serilog.Context;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Identity;

namespace Slotly.Api.Observability;

/// <summary>
/// Gives every request a correlation id: the caller's <c>X-Correlation-Id</c> when it is well formed,
/// otherwise the W3C trace id. Echoed on the response, added to every ProblemDetails, and pushed onto
/// the Serilog log context so every log line of the request carries it.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string Header = "X-Correlation-Id";
    public const int MaxLength = 64;

    internal const string Item = "Slotly.CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        var id = context.Request.Headers.TryGetValue(Header, out var inbound) && IsWellFormed(inbound.ToString())
            ? inbound.ToString()
            : Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");

        context.Items[Item] = id;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[Header] = id;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", id))
        {
            await next(context);
        }
    }

    /// <summary>Accept only short, plain ids: the value goes into logs and response headers.</summary>
    public static bool IsWellFormed(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= MaxLength
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
}

/// <summary>
/// Pushes the resolved tenant (and, once known, the user) onto the log context, so every log line
/// written while handling the request names the tenant it was for. Runs straight after tenant resolution.
/// </summary>
public sealed class TenantLogContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var tenant = context.GetTenantResolution()?.Tenant;
        using (LogContext.PushProperty("TenantId", tenant?.PublicId))
        {
            await next(context);
        }
    }
}

public static class ObservabilityExtensions
{
    public static string? GetCorrelationId(this HttpContext context) =>
        context.Items.TryGetValue(CorrelationIdMiddleware.Item, out var id) ? id as string : null;

    /// <summary>
    /// Serilog for the whole host. Sinks and levels come from the <c>Serilog</c> configuration section;
    /// any <c>ILogEventSink</c> registered in DI is added too. Events still flow to other registered
    /// logger providers (<c>writeToProviders</c>), which the tests use to observe security events.
    /// </summary>
    public static WebApplicationBuilder AddSlotlySerilog(this WebApplicationBuilder builder)
    {
        // Serilog is added as ONE logging provider rather than replacing the logger factory, so every
        // other provider (tests, a future OpenTelemetry exporter) still receives the standard event
        // ids, categories and message text. Security events are matched on exactly those.
        var logger = new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", "Slotly.Api")
            .CreateLogger();

        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(logger, dispose: true);
        builder.Services.AddSingleton<Serilog.ILogger>(logger);
        builder.Services.AddSingleton(new DiagnosticContext(logger));
        builder.Services.AddSingleton<IDiagnosticContext>(sp => sp.GetRequiredService<DiagnosticContext>());
        return builder;
    }

    /// <summary>One structured line per request, carrying the correlation id, tenant, user and impersonation.</summary>
    public static IApplicationBuilder UseSlotlyRequestLogging(this IApplicationBuilder app) =>
        app.UseSerilogRequestLogging(options =>
        {
            options.Logger = app.ApplicationServices.GetRequiredService<Serilog.ILogger>();
            options.EnrichDiagnosticContext = (diagnostics, http) =>
            {
                diagnostics.Set("CorrelationId", http.GetCorrelationId());
                diagnostics.Set("TenantId", http.GetTenantResolution()?.Tenant?.PublicId);
                diagnostics.Set("TenantSource", http.GetTenantResolution()?.Source.ToString());

                var user = http.RequestServices.GetService<ICurrentUser>();
                if (user is { Kind: not PrincipalKind.Anonymous })
                {
                    diagnostics.Set("PrincipalKind", user.Kind.ToString());
                    diagnostics.Set("UserId", user.PublicId);
                    diagnostics.Set("ImpersonationSessionId", user.Impersonation?.SessionPublicId);
                }
            };
        });
}

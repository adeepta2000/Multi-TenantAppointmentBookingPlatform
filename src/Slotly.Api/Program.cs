using Slotly.Api.Endpoints;
using Slotly.Api.Errors;
using Slotly.Api.RateLimiting;
using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application;
using Slotly.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsProduction() && !Slotly.Infrastructure.DependencyInjection.HasRedis(builder.Configuration))
{
    // Tenant resolution runs on every request; in production its cache is shared across instances.
    throw new InvalidOperationException("ConnectionStrings:Redis must be configured in production.");
}

builder.Services.AddSlotlyApplication();
builder.Services.AddSlotlyInfrastructure(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<TenantIsolationExceptionHandler>();

var hostOptions = builder.Configuration.GetSection(TenantHostOptions.Section).Get<TenantHostOptions>() ?? new TenantHostOptions();
builder.Services.AddSingleton(new TenantHostClassifier(hostOptions));
builder.Services.AddSingleton<SecurityEvents>();
builder.Services.AddSlotlyJwtAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddSlotlyRateLimiting(builder.Configuration);

var app = builder.Build();

// ORDER MATTERS. Tenant resolution (custom domain -> subdomain -> X-Api-Key) runs BEFORE authentication;
// the JWT claim step and the host/claim match check run straight AFTER it, on validated claims only.
// The rate limiter runs once the tenant is known, so it can partition by tenant.
app.UseExceptionHandler();
app.UseRouting();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthentication();
app.UseMiddleware<TenantClaimMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).DisableRateLimiting();
app.MapPublicBookingPageEndpoints();
app.MapProbeCustomerEndpoints();

app.Run();

public partial class Program;

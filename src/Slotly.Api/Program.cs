using Slotly.Api.Bookings;
using Slotly.Api.Endpoints;
using Slotly.Api.Errors;
using Slotly.Api.Identity;
using Slotly.Api.Observability;
using Slotly.Api.RateLimiting;
using Slotly.Api.Scheduling;
using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application;
using Slotly.Application.Identity;
using Slotly.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.AddSlotlySerilog();

var hasRedis = Slotly.Infrastructure.DependencyInjection.HasRedis(builder.Configuration);
if (builder.Environment.IsProduction() && !hasRedis)
{
    // Tenant resolution runs on every request; in production its cache is shared across instances.
    throw new InvalidOperationException("ConnectionStrings:Redis must be configured in production.");
}

builder.Services.AddSlotlyApplication();
builder.Services.AddSlotlyInfrastructure(builder.Configuration);

// ProblemDetails everywhere: handled exceptions name the constraint, and anything unexpected is a 500
// with a correlation id, never a stack trace. Handlers run in registration order.
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblems.Customize);
builder.Services.AddExceptionHandler<TenantIsolationExceptionHandler>();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddExceptionHandler<RequestConflictExceptionHandler>();
builder.Services.AddExceptionHandler<UnhandledExceptionHandler>();

var hostOptions = builder.Configuration.GetSection(TenantHostOptions.Section).Get<TenantHostOptions>() ?? new TenantHostOptions();
builder.Services.AddSingleton(new TenantHostClassifier(hostOptions));
builder.Services.AddSingleton<SecurityEvents>();
builder.Services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
builder.Services.AddSlotlyJwtAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddSlotlyAuthorization();
builder.Services.AddSlotlyRateLimiting(builder.Configuration);
builder.Services.AddSlotlyHealthChecks(hasRedis);

var swaggerEnabled = builder.Configuration.GetValue("Swagger:Enabled", builder.Environment.IsDevelopment());
if (swaggerEnabled)
{
    builder.Services.AddSlotlyOpenApi();
}

var app = builder.Build();

// ORDER MATTERS.
// 1. Correlation id first, so every log line and every ProblemDetails carries it.
// 2. Tenant resolution (custom domain -> subdomain -> X-Api-Key) runs BEFORE authentication; the JWT claim
//    step, the host/claim match check and the tenant/platform audience wall run straight AFTER it, on
//    validated claims only.
// 3. The rate limiter runs once the tenant is known, so it can partition by tenant.
// 4. The principal is bound (and checked still active) after throttling, then impersonated requests are
//    audited ahead of execution, then authorization runs its policies.
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSlotlyRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
if (swaggerEnabled)
{
    app.UseSlotlyOpenApi();
}

app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthentication();
app.UseMiddleware<TenantClaimMiddleware>();
app.UseMiddleware<TenantLogContextMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<PrincipalMiddleware>();
app.UseMiddleware<ImpersonationAuditMiddleware>();
app.UseAuthorization();

// 5. Lifecycle (FR-1.6, BR-13): a suspended or cancelled tenant's data is read-only, from every surface.
app.UseMiddleware<TenantLifecycleGuardMiddleware>();

app.MapSlotlyHealthChecks();
app.MapPublicBookingPageEndpoints();
app.MapProbeCustomerEndpoints();
app.MapAuthEndpoints();
app.MapTeamEndpoints();
app.MapPlatformEndpoints();
app.MapSignupEndpoints();
app.MapTenantAccountEndpoints();
app.MapLocationEndpoints();
app.MapCatalogEndpoints();
app.MapStaffEndpoints();
app.MapBookingEndpoints();

// The Serilog provider owns its logger and flushes it when the host disposes.
app.Run();

public partial class Program;

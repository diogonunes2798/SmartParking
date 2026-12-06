using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Parking.Api.Composition;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Health;
using Parking.Api.OpenApi;
using Parking.Api.Security;
using Parking.Application.Time;
using Parking.Infrastructure.PersonalData;
using Parking.Telemetry;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var clock = OffsetTimeProvider.FromSetting(builder.Configuration[OffsetTimeProvider.SettingName]);
builder.Services.AddSingleton<TimeProvider>(clock);
builder.Services.AddParkingProblemDetails();
builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
builder.Services.AddParkingAuthentication();
builder.Services.AddPersonalDataProtection(builder.Configuration);
builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddParkingTelemetry(
    builder.Configuration, "parking-api", tracing => tracing.AddAspNetCoreInstrumentation(), metrics => metrics.AddAspNetCoreInstrumentation());
builder.Services.AddApplication(builder.Configuration);
builder.Services.AddEndpoints();
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

var app = builder.Build();

app.Logger.ClockStarted(clock);

app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    // security.md: HSTS and HTTPS redirection outside Development (RNF-06). The health endpoints stay reachable
    // over plain HTTP: the container's healthcheck reads them on a loopback-only port (F3 step 12e).
    app.UseHsts();
    app.UseWhen(context => !context.Request.Path.StartsWithSegments("/health"), branch => branch.UseHttpsRedirection());
}

// Turns the empty 401/403/404 of the framework into ProblemDetails.
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous();
}

app.MapHealthEndpoints();
app.MapEndpoints();

await app.RunAsync();

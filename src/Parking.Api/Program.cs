using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Parking.Api.Composition;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Health;
using Parking.Api.OpenApi;
using Parking.Api.Security;
using Parking.Telemetry;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddParkingProblemDetails();
builder.Services.AddParkingAuthentication();
builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddParkingTelemetry(
    builder.Configuration, "parking-api", tracing => tracing.AddAspNetCoreInstrumentation(), metrics => metrics.AddAspNetCoreInstrumentation());
builder.Services.AddApplication(builder.Configuration);
builder.Services.AddEndpoints();
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

var app = builder.Build();

app.UseExceptionHandler();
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

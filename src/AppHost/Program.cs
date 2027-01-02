using System.Text.Json.Serialization;
using Battles;
using Catalog;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Players;
using Shared.Infrastructure.Logging;
using Shared.Infrastructure.Persistence;
using Shared.Infrastructure.Telemetry;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddArenaLogging();
builder.Services.AddArenaTelemetry(builder.Configuration, builder.Environment);

// The silo shares this process with the web host (ADR-0002).
// Clustering, grain storage and reminders follow the configuration:
// Table Storage, or one silo that keeps everything in memory.
builder.UseOrleans(silo =>
{
    silo.AddArenaClustering(builder.Configuration, builder.Environment);
    silo.AddArenaStorage(builder.Configuration, builder.Environment);
});

builder.Services
    .AddCatalogModule()
    .AddBattlesModule()
    .AddPlayersModule();

// Numbers are JSON numbers only. The web default also reads them
// from strings, and the OpenAPI document would then type every
// integer as "integer or string".
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);

// The document the frontend's Kiota client is generated from
// (ADR-0004). It names no server: a client is told its base URL.
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "Orleans Monster Arena API";
    document.Servers = [];

    return Task.CompletedTask;
}));

builder.Services.AddFrontendCors();

// RFC 9457 error responses for unhandled exceptions and malformed
// JSON payloads (matching the ValidationProblem endpoints).
builder.Services.AddProblemDetails();

// The checks themselves come with what they watch: one per module
// database, and Table Storage when the silo persists to it.
builder.Services.AddHealthChecks();

var app = builder.Build();

// ADR-0011: the cold path needs SQL Server in every environment.
// Outside Development no migration runs at startup, so check the
// setting here instead of waiting for the first request to fail.
_ = app.Configuration.GetRequiredSqlConnectionString();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
}

app.UseStatusCodePages();

app.UseCors();

app.MapOpenApi();

app.MapCatalogEndpoints();
app.MapBattlesEndpoints();
app.MapPlayersEndpoints();

// Liveness: the process answers. No check runs, so an outage of
// SQL Server or Table Storage never gets the host restarted.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });

// Readiness: every registered check has to pass.
app.MapHealthChecks("/health/ready");

// Development (and the tests) bring every module schema up to date
// before the silo serves the first grain; deployments apply a
// migration bundle instead.
if (app.Environment.IsDevelopment())
{
    await app.Services.MigrateModuleDatabasesAsync();
}

await app.RunAsync();

/// <summary>
/// Partial marker that makes the implicit entry-point class
/// visible to <c>WebApplicationFactory</c>-based tests.
/// </summary>
public partial class Program;

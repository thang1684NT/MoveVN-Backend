using Microsoft.EntityFrameworkCore;
using MoveVN.Application;
using MoveVN.Application.Modules.Ai.Interfaces;
using MoveVN.Infrastructure.Extensions;
using MoveVN.Infrastructure.Persistence;

// Local measurement host: no workers, migrations, seed or business writes.
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
DotNetEnv.Env.Load(Path.Combine(root, ".env"), new DotNetEnv.LoadOptions(clobberExistingVars: false));
var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Configuration.AddEnvironmentVariables();
var connection = new Npgsql.NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("DB_CONNECTION")) {
    Options = "-c default_transaction_read_only=on"
};
builder.Configuration["ConnectionStrings:DefaultConnection"] = connection.ConnectionString;
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.ConfigureAll<Microsoft.Extensions.Http.HttpClientFactoryOptions>(options =>
    options.HttpMessageHandlerBuilderActions.Add(http => http.AdditionalHandlers.Add(new ProbeTimingHandler())));
var app = builder.Build();
app.MapGet("/health", () => Results.Ok(new { mode = "read-only measurement" }));
app.MapGet("/api/admin/ai/runtime-config/{task}", async (string task, HttpRequest request, IAiSystemService service, CancellationToken ct) => {
    var expected = Environment.GetEnvironmentVariable("AI_SEARCH_API_KEY");
    if (string.IsNullOrEmpty(expected) || request.Headers["X-API-Key"] != expected) return Results.Unauthorized();
    var config = await service.GetRuntimeConfigAsync(task, ct);
    return config is null ? Results.NotFound() : Results.Ok(new { data = config });
});
app.MapPost("/probe/run", LatencyRun.Run);
await app.RunAsync("http://127.0.0.1:5171");

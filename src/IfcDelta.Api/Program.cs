using System.Text.Json.Serialization;
using IfcDelta.Api.Ai;
using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using IfcDelta.Api.Processing;
using IfcDelta.Api.Storage;
using IfcDelta.Core;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;
using Xbim.Common.Configuration;

// Local development: load the git-ignored IfcDelta/.env into environment variables.
// Real environment variables (CI, Azure App Service) always win.
DotNetEnv.Env.NoClobber().TraversePath().Load();

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

// ---------- Data ----------
services.AddDbContext<AppDbContext>((sp, options) =>
{
    var cs = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default");
    if (ConnectionStrings.IsMissing(cs))
    {
        throw new InvalidOperationException(
            "ConnectionStrings:Default is not set. Copy .env.example to .env and paste the Neon `dev` connection string.");
    }

    options.UseNpgsql(ConnectionStrings.Normalize(cs!)).UseSnakeCaseNamingConvention();
});

// ---------- Uploads and storage ----------
services.Configure<UploadOptions>(builder.Configuration.GetSection(UploadOptions.Section));
services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.Section));
services.AddScoped<IFileStore>(sp =>
{
    var storage = sp.GetRequiredService<IOptions<StorageOptions>>().Value;
    return storage.Provider.Equals("Database", StringComparison.OrdinalIgnoreCase)
        ? new DbFileStore(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<TimeProvider>())
        : new LocalFileStore(Path.Combine(sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath, storage.Root));
});
services.AddOptions<FormOptions>().Configure<IOptions<UploadOptions>>((form, uploads) =>
    form.MultipartBodyLengthLimit = uploads.Value.MaxBytes + (1024 * 1024));
builder.WebHost.ConfigureKestrel((ctx, kestrel) =>
    kestrel.Limits.MaxRequestBodySize = ctx.Configuration.GetValue($"{UploadOptions.Section}:MaxBytes", new UploadOptions().MaxBytes) + (1024 * 1024));

// ---------- Background processing and live progress ----------
services.AddSingleton(TimeProvider.System);
services.AddSingleton(Options.Create(DiffOptions.Default));
services.AddSingleton<JobQueue>();
services.AddScoped<VersionParser>();
services.AddScoped<DiffRunner>();
services.AddHostedService<ProcessingWorker>();
services.Configure<DemoOptions>(builder.Configuration.GetSection(DemoOptions.Section));
services.AddHostedService<DemoSeeder>();
services.AddDemoGuards();
services.AddSingleton<IProgressNotifier, SignalRProgressNotifier>();
services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ---------- AI: "ask the diff" (ADR 0004) ----------
services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.Section));
services.AddSingleton<IAiProviders, ConfiguredAiProviders>();
services.AddSingleton<AskService>();
services.AddSingleton<AskQuota>();

// ---------- HTTP ----------
services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddProblemDetails();
services.AddOpenApi();
services.AddHealthChecks();
services.AddCors();
services.AddOptions<CorsOptions>().Configure<IConfiguration>((cors, config) =>
{
    var origins = (config["CORS_ORIGINS"] ?? "http://localhost:5173")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Credentials are needed by the SignalR JS client.
    cors.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});

var app = builder.Build();

// Route xBIM's own logging into ASP.NET Core logging (otherwise it prints a "not configured" notice).
if (!XbimServices.Current.IsBuilt)
{
    XbimServices.Current.ConfigureServices(s => s.AddXbimToolkit(c => c.AddLoggerFactory(app.Services.GetRequiredService<ILoggerFactory>())));
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseRateLimiter();

app.MapOpenApi();
app.MapScalarApiReference(); // interactive API docs at /scalar
app.MapHealthChecks("/health");
app.MapIfcDeltaApi();
app.MapHub<ProgressHub>(ProgressHub.Path);
app.MapGet("/", () => Results.Redirect("/scalar")).ExcludeFromDescription();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

await app.RunAsync();

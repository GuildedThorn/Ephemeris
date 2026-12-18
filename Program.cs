using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Ephemeris.Indexing;
using Ephemeris.Mcp;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Serilog.Sinks.Grafana.Loki;

// Local development may use a private .env file. Production, CI, and NixOS
// deployments can provide the same values through ordinary environment vars.
if (File.Exists(".env")) DotNetEnv.Env.Load(".env");

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("Resources/config.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

IConfiguration configuration = builder.Configuration;
IServiceCollection services = builder.Services;

// Console logs are always available. Loki is an optional observability sink,
// never a runtime dependency.
var logConfig = new LoggerConfiguration()
    .MinimumLevel.Information()
    .Enrich.FromLogContext()
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}");
string? lokiUri = configuration["Loki:Uri"];
if (!string.IsNullOrWhiteSpace(lokiUri))
{
    logConfig = logConfig.WriteTo.GrafanaLoki(lokiUri, labels:
    [
        new LokiLabel { Key = "app", Value = "ephemeris" },
        new LokiLabel { Key = "env", Value = builder.Environment.EnvironmentName },
    ]);
}
Log.Logger = logConfig.CreateLogger();
builder.Host.UseSerilog();

services.AddSingleton<EphemerisPaths>();
services.AddHttpClient();
services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });
services.AddEndpointsApiExplorer();
services.AddSwaggerGen();
services.AddHealthChecks();
services.AddHttpContextAccessor();

// Resolve paths and credentials lazily. WebApplicationFactory and deployment
// hosts can still add final configuration sources after Program begins, without
// accidentally opening the user's default database.
services.AddSingleton<SymmetricSecurityKey>(provider => CreateSigningKey(
    provider.GetRequiredService<EphemerisPaths>(),
    provider.GetRequiredService<IConfiguration>()));
services.AddSingleton<SigningCredentials>(provider => new SigningCredentials(
    provider.GetRequiredService<SymmetricSecurityKey>(),
    SecurityAlgorithms.HmacSha256));

string[] corsOrigins = configuration.GetSection("Cors:Origins").Get<string[]>()
    ?? ["https://localhost:5173"];
services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy => policy
        .WithOrigins(corsOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

services.AddAuthorizationBuilder()
    .AddPolicy("PrivilegedOnly", policy => policy.RequireRole("owner", "user"));
services.AddAuthentication(options =>
    {
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer();
services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<SymmetricSecurityKey, IConfiguration>((options, signingKey, authConfiguration) =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = authConfiguration["Jwt:Issuer"] ?? "ephemeris",
            ValidAudience = authConfiguration["Jwt:Audience"] ?? "ephemeris",
            IssuerSigningKey = signingKey,
            NameClaimType = "name",
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.TryGetValue("token", out string? token))
                    context.Token = token;
                return Task.CompletedTask;
            },
        };
    });

services.AddSignalR(options =>
        options.EnableDetailedErrors = builder.Environment.IsDevelopment())
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PayloadSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
    });

// Ephemeris core: durable graph, ingestion, intelligence, proposals, and the
// local integration credential shared by MCP and Celestial.
services.AddSingleton<EphemerisStore>();
services.AddSingleton<ProjectQueryService>();
services.AddSingleton<VaultIndexer>();
services.AddSingleton<GitRepositoryIndexer>();
services.AddSingleton<GitHubIndexer>();
services.AddSingleton<IndexCoordinator>();
services.AddSingleton<IndexingWorker>();
services.AddHostedService(provider => provider.GetRequiredService<IndexingWorker>());
services.AddSingleton<LlmSettingsStore>();
services.AddSingleton<ILlmCommandRunner, LlmCommandRunner>();
services.AddSingleton<LlmProviderRouter>();
services.AddSingleton<ILlmProvider>(provider => provider.GetRequiredService<LlmProviderRouter>());
services.AddSingleton<ProposalService>();
services.AddSingleton<ProjectIntelligenceService>();
services.AddSingleton<PulseService>();
services.AddSingleton<LocalApiTokenService>();
services.AddSingleton<JwtTokenService>();

services.AddSingleton<WebAuthnChallengeStore>();
services.AddFido2(options =>
{
    options.ServerDomain = configuration["Fido2:ServerDomain"] ?? "localhost";
    options.ServerName = configuration["Fido2:ServerName"] ?? "Ephemeris";
    options.Origins = new HashSet<string>(
        configuration.GetSection("Fido2:Origins").Get<string[]>()
        ?? ["https://localhost:5173"]);
});

services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
    options.Preload = true;
});

services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => FixedWindow(
        "auth:" + ClientIdentity(context), permitLimit: 10, TimeSpan.FromMinutes(1)));
    options.AddPolicy("intelligence", context => FixedWindow(
        "intelligence:" + ClientIdentity(context), permitLimit: 12, TimeSpan.FromMinutes(1)));
    options.AddPolicy("local-api", context => FixedWindow(
        "local-api:" + ClientIdentity(context), permitLimit: 120, TimeSpan.FromMinutes(1)));
});

var app = builder.Build();

// Fail fast if persistence cannot initialize. Constructing the token service
// also writes the private integration descriptor consumed by coding agents and
// the Celestial plugin.
await app.Services.GetRequiredService<EphemerisStore>().InitializeAsync();
_ = app.Services.GetRequiredService<LocalApiTokenService>();

app.UseForwardedHeaders();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
}

// Ephemeris intentionally exposes its agent and Celestial integrations over
// loopback HTTP. Public deployments should terminate TLS at the reverse proxy;
// an application-level redirect would break the generated local descriptor.

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=()";
    string csp =
        "default-src 'self'; base-uri 'self'; object-src 'none'; frame-ancestors 'none'; " +
        "img-src 'self' data: https:; font-src 'self' data:; " +
        "style-src 'self' 'unsafe-inline'; script-src 'self'; " +
        "connect-src 'self' ws: wss:; form-action 'self'";
    headers["Content-Security-Policy"] = app.Environment.IsDevelopment()
        ? csp
        : csp + "; upgrade-insecure-requests";
    await next();
});

static void SetStaticCache(StaticFileResponseContext context)
{
    HttpResponse response = context.Context.Response;
    if (context.Context.Request.Path.StartsWithSegments("/assets"))
        response.Headers.CacheControl = "public, max-age=31536000, immutable";
    else if (string.Equals(context.File.Name, "index.html", StringComparison.OrdinalIgnoreCase))
        response.Headers.CacheControl = "no-cache";
    else
        response.Headers.CacheControl = "public, max-age=604800";
}

app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = SetStaticCache });
app.UseRouting();
app.UseCors("AllowFrontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHub<RealtimeHub>("/hub").RequireCors("AllowFrontend");
app.MapControllers().RequireCors("AllowFrontend");
app.MapHealthChecks("/health").AllowAnonymous();
app.MapMcp();

// Preserve real 404s for backend/integration paths while supporting all current
// and future nested React routes without a server route for each one.
app.MapFallback(context =>
{
    PathString path = context.Request.Path;
    if (path.StartsWithSegments("/api")
        || path.StartsWithSegments("/hub")
        || path.StartsWithSegments("/mcp")
        || path.StartsWithSegments("/health"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }

    bool knownSpaRoute = path == "/"
        || path.StartsWithSegments("/login")
        || path.StartsWithSegments("/register")
        || path.StartsWithSegments("/dashboard")
        || path.StartsWithSegments("/pulse")
        || path.StartsWithSegments("/projects")
        || path.StartsWithSegments("/proposals")
        || path.StartsWithSegments("/sources")
        || path.StartsWithSegments("/settings");
    return ServeSpaIndex(context,
        knownSpaRoute ? StatusCodes.Status200OK : StatusCodes.Status404NotFound);
});

await app.RunAsync();

static RateLimitPartition<string> FixedWindow(
    string partitionKey,
    int permitLimit,
    TimeSpan window) =>
    RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ =>
        new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });

static string ClientIdentity(HttpContext context) =>
    context.User.Identity?.Name
    ?? context.Connection.RemoteIpAddress?.ToString()
    ?? "unknown";

static SymmetricSecurityKey CreateSigningKey(
    EphemerisPaths paths,
    IConfiguration configuration)
{
    string secret = paths.GetOrCreateSecret(
        configuration, "Jwt:Key", "jwt.key", 32);
    byte[] bytes;
    try
    {
        bytes = Convert.FromBase64String(secret);
    }
    catch (FormatException exception)
    {
        throw new InvalidOperationException(
            "Jwt:Key must be a base64-encoded HMAC key.", exception);
    }
    if (bytes.Length < 32)
        throw new InvalidOperationException(
            "Jwt:Key must decode to at least 32 bytes.");
    return new SymmetricSecurityKey(bytes);
}

static Task ServeSpaIndex(HttpContext context, int statusCode)
{
    context.Response.StatusCode = statusCode;
    context.Response.ContentType = "text/html; charset=utf-8";
    string indexPath = Path.Combine(
        context.RequestServices.GetRequiredService<IHostEnvironment>().ContentRootPath,
        "wwwroot", "index.html");
    return File.Exists(indexPath)
        ? context.Response.SendFileAsync(indexPath)
        : Task.CompletedTask;
}

// Exposed so integration tests can boot the real application.
public partial class Program { }

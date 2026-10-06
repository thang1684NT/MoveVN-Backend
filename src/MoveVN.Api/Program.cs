using MoveVN.Api.Extensions;
using MoveVN.Api.Hubs;
using MoveVN.Api.Services;
using MoveVN.Application;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Infrastructure.Extensions;
using MoveVN.Infrastructure.Persistence;
using DotNetEnv;
using FluentValidation.AspNetCore;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Threading.RateLimiting;

var envFilePath = FindEnvFile();
if (envFilePath is not null)
{
    Env.Load(envFilePath);
}

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

var dataProtectionKeysPath = Path.Combine(builder.Environment.ContentRootPath, "..", "..", ".keys");
Directory.CreateDirectory(dataProtectionKeysPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));

builder.Configuration["ConnectionStrings:DefaultConnection"] =
    PostgresConnectionSettings.Normalize(GetRequiredEnvironmentVariable("DB_CONNECTION"));
builder.Configuration["Jwt:Key"] = GetRequiredEnvironmentVariable("JWT_KEY");
builder.Configuration["Jwt:Issuer"] = GetRequiredEnvironmentVariable("JWT_ISSUER");
builder.Configuration["Jwt:Audience"] = GetRequiredEnvironmentVariable("JWT_AUDIENCE");
builder.Configuration["Jwt:ExpireMinutes"] = GetRequiredEnvironmentVariable("JWT_EXPIRE_MINUTES");
builder.Configuration["AI_VERIFICATION_API_KEY"] = GetRequiredEnvironmentVariable("AI_VERIFICATION_API_KEY");

// Chốt Google ClientId 1 lần lúc startup (đã chứng minh đọc được ở đây),
// rồi inject qua singleton — không đọc IConfiguration lúc request nữa.
// Dùng FirstNonEmpty thay vì ??: appsettings.json có sẵn "Google:ClientId": ""
// (chuỗi rỗng, không phải null) sẽ làm ?? dừng lại sai chỗ.
var googleClientId = FirstNonEmpty(
    builder.Configuration["Google:ClientId"],
    builder.Configuration["GOOGLE_CLIENT_ID"],
    Environment.GetEnvironmentVariable("GOOGLE_CLIENT_ID"));
builder.Services.AddSingleton(new MoveVN.Application.Modules.Auth.GoogleAuthOptions { ClientId = googleClientId });

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHangfire(configuration => configuration
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(options =>
        options.UseNpgsqlConnection(builder.Configuration.GetConnectionString("DefaultConnection")!)));
builder.Services.AddHangfireServer(options =>
{
    options.ServerName = $"{Environment.MachineName}:movevn";
    options.WorkerCount = 2;
});
builder.Services.AddScoped<BookingAutoCancelJob>();
builder.Services.AddScoped<VehicleEmbeddingJob>();
builder.Services.AddScoped<AssistantIndexJob>();
builder.Services.AddScoped<AssistantJob>();
builder.Services.AddSingleton<AssistantScheduler>();
builder.Services.AddSingleton<MoveVN.Application.Modules.Assistant.IAssistantScheduler>(sp => sp.GetRequiredService<AssistantScheduler>());
builder.Services.AddHostedService<AssistantWorker>();
builder.Services.AddSingleton<MoveVN.Application.Modules.Assistant.IAssistantEvents, AssistantEvents>();
builder.Services.AddScoped<IVehicleEmbeddingScheduler, HangfireVehicleEmbeddingScheduler>();

builder.Services.AddFluentValidationAutoValidation(config => config.DisableDataAnnotationsValidation = true);
builder.Services.AddFluentValidationClientsideAdapters();
builder.Services.AddHttpClient();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserContext, CurrentUserContext>();
builder.Services.AddScoped<INotificationRealtimeDispatcher, SignalRNotificationRealtimeDispatcher>();
builder.Services.AddScoped<IChatRealtimeDispatcher, SignalRChatRealtimeDispatcher>();
builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
});
builder.Services.AddSignalR();
builder.Services.AddHostedService<PresenceCleanupService>();
builder.Services.AddHostedService<EmailDeliveryBackgroundService>();
builder.Services.AddHostedService<BookingReminderBackgroundService>();
    builder.Services.AddHostedService<ContractLifecycleBackgroundService>();

const string frontendCorsPolicy = "Frontend";
var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy(frontendCorsPolicy, policy =>
    {
        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.CustomSchemaIds(type => type.FullName?.Replace("+", "."));

    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "MoveVN API",
        Version = "v1",
        Description = "Base ASP.NET Core Web API following Clean Architecture."
    });

    var jwtSecurityScheme = new OpenApiSecurityScheme
    {
        BearerFormat = "JWT",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = JwtBearerDefaults.AuthenticationScheme,
        Description = "Input your JWT token in this format: Bearer {your token here}.",
        Reference = new OpenApiReference
        {
            Id = JwtBearerDefaults.AuthenticationScheme,
            Type = ReferenceType.SecurityScheme
        }
    };

    options.AddSecurityDefinition(jwtSecurityScheme.Reference.Id, jwtSecurityScheme);
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        { jwtSecurityScheme, Array.Empty<string>() }
    });
});

var jwtKey = builder.Configuration["Jwt:Key"]!;
var jwtIssuer = builder.Configuration["Jwt:Issuer"]!;
var jwtAudience = builder.Configuration["Jwt:Audience"]!;

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;

                if (!string.IsNullOrWhiteSpace(accessToken)
                    && (path.StartsWithSegments("/hubs/presence")
                        || path.StartsWithSegments("/hubs/notifications")
                        || path.StartsWithSegments("/hubs/chat")))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var jti = context.Principal?.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
                var tokenSessionService = context.HttpContext.RequestServices.GetRequiredService<ITokenSessionService>();

                if (string.IsNullOrWhiteSpace(jti) || !await tokenSessionService.IsActiveAsync(jti, context.HttpContext.RequestAborted))
                {
                    context.Fail("Token session is inactive.");
                }
            }
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(options =>
{
    options.AddAuthPolicies();
    options.AddMiscPolicies();
    options.AddPolicy("AssistantWrite", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.AddHealthChecks().AddCheck<AssistantStorageHealthCheck>("assistant-storage");

var app = builder.Build();

// Gán lại sau Build: builder.Configuration đọc TRƯỚC Build có thể chưa thấy env
// (thực nghiệm: pre-Build null nhưng post-Build True), nên chốt giá trị tại đây.
var googleOptions = app.Services.GetRequiredService<MoveVN.Application.Modules.Auth.GoogleAuthOptions>();
if (string.IsNullOrWhiteSpace(googleOptions.ClientId))
{
    googleOptions.ClientId = FirstNonEmpty(
        app.Configuration["Google:ClientId"],
        app.Configuration["GOOGLE_CLIENT_ID"],
        Environment.GetEnvironmentVariable("GOOGLE_CLIENT_ID"));
}

await app.ApplyDatabaseMigrationsAsync();

var recurringJobManager = app.Services.GetRequiredService<IRecurringJobManager>();
recurringJobManager.AddOrUpdate<AssistantIndexJob>("assistant-policy-index", job => job.RunAsync(CancellationToken.None), "*/10 * * * *");
recurringJobManager.AddOrUpdate<AssistantIndexJob>("assistant-vehicle-index", job => job.ReconcileVehiclesAsync(CancellationToken.None), "0 * * * *");
recurringJobManager.AddOrUpdate<AssistantJob>("assistant-pending-work", job => job.RunAsync(CancellationToken.None),
    "* * * * *", new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
recurringJobManager.AddOrUpdate<BookingAutoCancelJob>(
    "booking-auto-cancel",
    job => job.RunAsync(CancellationToken.None),
    "*/5 * * * *",
    new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

app.UseGlobalExceptionMiddleware();
app.Use(async (context, next) =>
{
    if (app.Configuration.GetValue<bool>("Assistant:StorageMaintenance") &&
        (context.Request.Path.StartsWithSegments("/api/assistant") ||
         context.Request.Path.StartsWithSegments("/api/support-tickets") && !HttpMethods.IsGet(context.Request.Method)))
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new { code = "ASSISTANT_MAINTENANCE", message = "Assistant storage maintenance in progress." });
        return;
    }
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors(frontendCorsPolicy);
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health/assistant");
app.MapHub<PresenceHub>("/hubs/presence");
app.MapHub<NotificationHub>("/hubs/notifications");
app.MapHub<ChatHub>("/hubs/chat");

app.Run();

static string GetRequiredEnvironmentVariable(string key)
{
    return Environment.GetEnvironmentVariable(key)
        ?? throw new InvalidOperationException($"Required environment variable '{key}' is missing.");
}

static string? FirstNonEmpty(params string?[] values)
{
    return values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}

static string? FindEnvFile()
{
    // Tìm .env từ nhiều điểm xuất phát: thư mục chạy lệnh + thư mục chứa binary.
    // Trước đây chỉ dò từ CurrentDirectory nên start backend từ published folder /
    // service / IDE với working dir khác là lặng lẽ mất toàn bộ env trong .env
    // (đúng ca GOOGLE_CLIENT_ID có trong file nhưng process không thấy).
    var candidates = new[]
    {
        Directory.GetCurrentDirectory(),
        AppContext.BaseDirectory
    };

    foreach (var start in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
    {
        DirectoryInfo? directory;
        try
        {
            directory = new DirectoryInfo(start);
        }
        catch
        {
            continue;
        }

        while (directory is not null)
        {
            var envFile = Path.Combine(directory.FullName, ".env");
            if (File.Exists(envFile))
            {
                return envFile;
            }

            directory = directory.Parent;
        }
    }

    return null;
}

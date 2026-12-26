using ImgToText.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.CookiePolicy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using STAR_MUTIMEDIA.Hubs;
using STAR_MUTIMEDIA.Services;
using STAR_MUTIMEDIA.Services.Observability;
using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using STAR.Application.Abstractions;
using STAR.Infrastructure.Caching;
using STAR.Infrastructure.Persistence;
using STAR.Infrastructure.Security;
using STAR.Infrastructure.Storage;
using STAR_MUTIMEDIA.Controllers;

var builder = WebApplication.CreateBuilder(args);
var configuredTessDataPath = builder.Configuration["TessDataPath"];
var fallbackTessDataPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "tessdata");
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
var useRedisSessions = builder.Configuration.GetValue<bool>("Session:UseRedis");
var redisConnection = builder.Configuration.GetConnectionString("Redis");
var maxApiRequestBytes = builder.Configuration.GetValue<long?>("Security:MaxApiRequestBytes") ?? (8 * 1024 * 1024);
var maxMultipartBytes = builder.Configuration.GetValue<long?>("Security:MaxMultipartBytes") ?? (16 * 1024 * 1024);
var enableHttpsRedirection = builder.Configuration.GetValue<bool?>("Security:EnableHttpsRedirection") ?? !builder.Environment.IsDevelopment();
var inferenceProviderConfig = builder.Configuration["Inference:Provider"] ?? "ort-cpu";
var storageRootPath = builder.Configuration["Storage:RootPath"] ?? Path.Combine(Directory.GetCurrentDirectory(), "Storage");
var databaseEnabled = builder.Configuration.GetValue<bool>("Database:Enabled");
var sqlServerConnection = builder.Configuration.GetConnectionString("SqlServer");
var databaseConfigured = databaseEnabled && !string.IsNullOrWhiteSpace(sqlServerConnection);
var ratePermitLimit = builder.Configuration.GetValue<int?>("Security:RateLimit:PermitLimit") ?? 120;
var rateWindowSeconds = builder.Configuration.GetValue<int?>("Security:RateLimit:WindowSeconds") ?? 60;
var rateQueueLimit = builder.Configuration.GetValue<int?>("Security:RateLimit:QueueLimit") ?? 20;
var effectiveTessDataPath = string.IsNullOrWhiteSpace(configuredTessDataPath)
    ? fallbackTessDataPath
    : (Path.IsPathRooted(configuredTessDataPath)
        ? configuredTessDataPath
        : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), configuredTessDataPath)));

// ---------------------- SERVICE REGISTRATION ----------------------
// Add MVC controllers with views
var mvcBuilder = builder.Services.AddControllersWithViews();
if (!builder.Environment.IsDevelopment())
{
    mvcBuilder.ConfigureApplicationPartManager(manager =>
    {
        manager.FeatureProviders.Add(new ExcludeTestControllerFeatureProvider());
    });
}
builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 5 * 1024 * 1024;
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = maxMultipartBytes;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var clientKey = context.Connection.RemoteIpAddress?.ToString() ?? "unknown-client";
        return RateLimitPartition.GetFixedWindowLimiter(clientKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ratePermitLimit,
            Window = TimeSpan.FromSeconds(rateWindowSeconds),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = rateQueueLimit
        });
    });
});

// Add Razor Pages support (required for MapRazorPages)
builder.Services.AddRazorPages();

// ---------------------- SESSION SETUP ----------------------
var redisActive = false;
if (useRedisSessions && !string.IsNullOrWhiteSpace(redisConnection) && IsRedisEndpointReachable(redisConnection))
{
    var normalizedRedisConfig = redisConnection.Contains("connectTimeout", StringComparison.OrdinalIgnoreCase)
        ? redisConnection
        : $"{redisConnection},connectTimeout=1000,syncTimeout=1000,asyncTimeout=1000";
    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = normalizedRedisConfig;
        options.InstanceName = builder.Configuration["Session:RedisInstanceName"] ?? "STAR_MUTIMEDIA";
    });
    redisActive = true;
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(builder.Configuration.GetValue<int?>("Session:IdleTimeoutMinutes") ?? 30);
    options.IOTimeout = TimeSpan.FromSeconds(builder.Configuration.GetValue<int?>("Session:IOTimeoutSeconds") ?? 10);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.Name = builder.Configuration["Session:CookieName"] ?? ".STAR_MUTIMEDIA.Session";
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AppCors", policy =>
    {
        if (corsOrigins.Length > 0)
        {
            policy.WithOrigins(corsOrigins)
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials();
        }
        else if (builder.Environment.IsDevelopment())
        {
            policy.AllowAnyOrigin()
                  .AllowAnyMethod()
                  .AllowAnyHeader();
        }
    });
});

// ---------------------- CUSTOM SERVICE REGISTRATION ----------------------
builder.Services.AddHttpClient("PythonAi", c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
});

// Tesseract engine pool (reuses native engines across OCR requests)
builder.Services.AddSingleton(_ => new TesseractEnginePool(effectiveTessDataPath, maxPerKey: 4));

// Image text service
builder.Services.AddScoped<IImageTextService>(provider =>
{
    var pool = provider.GetRequiredService<TesseractEnginePool>();
    return new ImageTextService(effectiveTessDataPath, pool);
});

// Test service is development-only to keep production container clean.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<IRealTimeDetectionService_test>(provider =>
    {
        return new RealTimeDetectionService_test(effectiveTessDataPath);
    });
}

// Persistence (SQL Server + EF Core 10, bounded async DetectionEvent writer, retention)
builder.Services.Configure<PersistenceOptions>(builder.Configuration.GetSection(PersistenceOptions.SectionName));
if (databaseConfigured)
{
    builder.Services.AddDbContextFactory<StarMultimediaDbContext>(options =>
    {
        options.UseSqlServer(sqlServerConnection, sql =>
        {
            sql.MigrationsAssembly(typeof(StarMultimediaDbContext).Assembly.FullName);
            sql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null);
        });
    });
    builder.Services.AddSingleton<IDetectionEventBatchSink, EfCoreDetectionEventBatchSink>();
    builder.Services.AddSingleton<DetectionEventWriter>();
    builder.Services.AddSingleton<IDetectionEventWriter>(sp => sp.GetRequiredService<DetectionEventWriter>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<DetectionEventWriter>());
    builder.Services.AddSingleton<RetentionCleanupService>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<RetentionCleanupService>());
}

// Real-time detection service
builder.Services.AddSingleton<IRealTimeDetectionService>(provider =>
{
    var eventWriter = provider.GetService<IDetectionEventWriter>();
    var runtimeStore = provider.GetService<PlatformRuntimeStore>();
    return new RealTimeDetectionService(effectiveTessDataPath, inferenceProviderConfig, eventWriter, runtimeStore);
});

builder.Services.AddMemoryCache();
builder.Services.Configure<CacheOptions>(options =>
{
    builder.Configuration.GetSection(CacheOptions.SectionName).Bind(options);
    if (!builder.Configuration.GetSection($"{CacheOptions.SectionName}:UseRedis").Exists())
        options.UseRedis = useRedisSessions;
    if (string.IsNullOrWhiteSpace(options.ConnectionString))
        options.ConnectionString = redisConnection ?? string.Empty;
});
builder.Services.AddSingleton<MemoryCacheService>();
builder.Services.AddSingleton<ICacheService>(sp =>
{
    var cacheOpts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CacheOptions>>();
    var memory = sp.GetRequiredService<MemoryCacheService>();
    if (cacheOpts.Value.UseRedis && !string.IsNullOrWhiteSpace(cacheOpts.Value.ConnectionString))
    {
        return new ResilientRedisCacheService(
            memory,
            cacheOpts,
            sp.GetRequiredService<ILogger<ResilientRedisCacheService>>());
    }
    return memory;
});

// Observability (production-grade logging + memory monitoring)
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<IFileStorageService>(_ => new LocalFileStorageService(storageRootPath));
builder.Services.AddSingleton<PlatformRuntimeStore>();
builder.Services.AddSingleton<BackendCameraGestureService>();
builder.Services.AddSingleton<PlatformPersistenceBridge>();
builder.Services.AddSingleton(_ => new AuthTokenService(
    builder.Configuration["Security:JwtSigningKey"],
    builder.Configuration.GetValue<int?>("Security:TokenLifetimeMinutes") ?? 60));
builder.Services.AddSingleton<IApplicationLoggingService, ApplicationLoggingService>();
builder.Services.AddSingleton<IMemoryMonitoringService, MemoryMonitoringService>();
builder.Services.AddHostedService<MemoryMonitoringBackgroundService>();

// ----------------------------------------------------------------------

// Build the app
var app = builder.Build();

// ---------------------- MIDDLEWARE PIPELINE ----------------------
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (enableHttpsRedirection)
{
    app.UseHttpsRedirection();
}
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseSession(); // Must be before Authorization
app.UseCookiePolicy(new CookiePolicyOptions
{
    MinimumSameSitePolicy = SameSiteMode.Lax,
    Secure = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always
});
app.UseCors("AppCors");
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        var contentLength = context.Request.ContentLength ?? 0;
        if (contentLength > maxApiRequestBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await context.Response.WriteAsJsonAsync(new
            {
                error = $"Payload too large. Max allowed is {maxApiRequestBytes} bytes."
            });
            return;
        }
    }
    await next();
});

// Lightweight API request timing log
app.Use(async (context, next) =>
{
    var sw = Stopwatch.StartNew();
    await next();
    sw.Stop();

    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        var logger = context.RequestServices.GetRequiredService<IApplicationLoggingService>();
        logger.LogEvent(
            category: "HttpRequest",
            message: $"{context.Request.Method} {context.Request.Path} => {context.Response.StatusCode}",
            metadata: new Dictionary<string, object>
            {
                ["elapsedMs"] = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                ["traceId"] = context.TraceIdentifier
            });
    }
});

// Optional unified Bearer JWT enforcement across ALL /api/* endpoints (v1 + legacy + v2)
// when Security:RequireAuth=true. Keeps health/readiness probes and login accessible.
app.Use(async (context, next) =>
{
    var requireAuth = context.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("Security:RequireAuth");
    if (requireAuth && context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isPublic =
            path.Equals("/api/v2/auth/login", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/system/health", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/detection/health", StringComparison.OrdinalIgnoreCase);

        if (!isPublic)
        {
            var authHeader = context.Request.Headers.Authorization.ToString();
            var tokenService = context.RequestServices.GetRequiredService<AuthTokenService>();
            var principal = authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? tokenService.ValidateToken(authHeader["Bearer ".Length..].Trim())
                : null;
            if (principal == null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "Authentication required. Supply a valid Bearer token."
                });
                return;
            }
            context.Items["StarPrincipal"] = principal;
        }
    }
    await next();
});

app.UseAuthorization();

// Map routes
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapRazorPages(); // Ensure Razor Pages work if used
app.MapHub<DetectionHub>("/detectionHub");

// ---------------------- DIRECTORY CHECKS ----------------------

// Ensure tessdata directory exists
if (!Directory.Exists(effectiveTessDataPath))
{
    Directory.CreateDirectory(effectiveTessDataPath);
    app.Logger.LogWarning("Created tessdata directory at {TessDataPath}. Place language files (e.g. eng.traineddata) in this folder.", effectiveTessDataPath);
}
else
{
    app.Logger.LogInformation("Using tessdata path: {TessDataPath}", effectiveTessDataPath);
}

if (redisActive)
{
    app.Logger.LogInformation("Session provider: Redis");
}
else if (useRedisSessions && !string.IsNullOrWhiteSpace(redisConnection))
{
    app.Logger.LogWarning("Session provider: InMemory fallback (configured Redis endpoint unreachable at startup).");
}
else
{
    app.Logger.LogWarning("Session provider: InMemory (single-instance mode).");
}

// Ensure cascades directory exists
var cascadesPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "cascades");
if (!Directory.Exists(cascadesPath))
{
    Directory.CreateDirectory(cascadesPath);
    app.Logger.LogWarning("Created cascades directory at {CascadesPath}. Download required Haar cascade XML files before detection demo.", cascadesPath);
}

var modelsPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "models");
var requiredModels = new[]
{
    "face_detection_yunet_2023mar.onnx",
    "emotion-ferplus-8.onnx",
    "yolov8n.onnx"
};

foreach (var modelFile in requiredModels)
{
    var fullModelPath = Path.Combine(modelsPath, modelFile);
    if (!File.Exists(fullModelPath))
    {
        app.Logger.LogWarning("Missing required model file: {ModelFile}", fullModelPath);
    }
}

app.MapGet("/ready", async (IServiceProvider services, CancellationToken ct) =>
{
    var missingItems = new List<string>();

    var requiredLanguageFile = Path.Combine(effectiveTessDataPath, "eng.traineddata");
    if (!File.Exists(requiredLanguageFile))
    {
        missingItems.Add(requiredLanguageFile);
    }

    foreach (var modelFile in requiredModels)
    {
        var fullModelPath = Path.Combine(modelsPath, modelFile);
        if (!File.Exists(fullModelPath))
        {
            missingItems.Add(fullModelPath);
        }
    }

    bool? dbReachable = null;
    if (databaseConfigured)
    {
        try
        {
            var dbFactory = services.GetService<IDbContextFactory<StarMultimediaDbContext>>();
            if (dbFactory != null)
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                dbReachable = await db.Database.CanConnectAsync(ct);
            }
        }
        catch
        {
            dbReachable = false;
        }
    }

    if (missingItems.Count > 0 || dbReachable == false)
    {
        return Results.Json(new
        {
            status = "NotReady",
            missing = missingItems,
            database = new { enabled = databaseConfigured, reachable = dbReachable }
        }, statusCode: 503);
    }

    return Results.Ok(new
    {
        status = "Ready",
        timestamp = DateTime.UtcNow,
        database = new { enabled = databaseConfigured, reachable = dbReachable }
    });
});

// Run the app
app.Run();

static bool IsRedisEndpointReachable(string connectionString)
{
    try
    {
        var firstEntry = connectionString.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(part => !part.Contains('='));
        if (string.IsNullOrWhiteSpace(firstEntry))
            return false;

        var host = firstEntry;
        var port = 6379;
        var colonIdx = firstEntry.LastIndexOf(':');
        if (colonIdx > 0 && int.TryParse(firstEntry[(colonIdx + 1)..], out var parsedPort))
        {
            host = firstEntry[..colonIdx];
            port = parsedPort;
        }

        using var tcp = new TcpClient();
        var connectTask = tcp.ConnectAsync(host, port);
        return connectTask.Wait(TimeSpan.FromMilliseconds(750)) && tcp.Connected;
    }
    catch
    {
        return false;
    }
}

internal sealed class ExcludeTestControllerFeatureProvider : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        var testController = feature.Controllers
            .FirstOrDefault(c => c.AsType() == typeof(DetectionController_test));
        if (testController != null)
        {
            feature.Controllers.Remove(testController);
        }
    }
}

public partial class Program { }

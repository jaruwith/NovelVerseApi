using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using NovelVerse.Api.Configuration;
using NovelVerse.Infrastructure.Authentication;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Middleware;
using Microsoft.AspNetCore.Http.Features;
using NovelVerse.Application.Features.Media;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.Timeouts;
using NovelVerse.Api.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;

namespace NovelVerse.Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApiFoundation(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        services
            .AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper));
            });
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper));
        });
        services.Configure<MvcOptions>(_ => { });
        var media = configuration.GetSection(MediaStorageOptions.SectionName)
            .Get<MediaStorageOptions>() ?? new MediaStorageOptions();
        services.Configure<FormOptions>(options =>
            options.MultipartBodyLengthLimit = media.MaxFileSizeBytes + 500_000);
        services.AddControllers().ConfigureApplicationPartManager(manager =>
            manager.FeatureProviders.Add(new DevelopmentOnlyControllerFeatureProvider(environment.IsDevelopment())));

        services.AddProblemDetails();
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddRequestTimeouts(options =>
        {
            options.AddPolicy("creator-dashboard", new RequestTimeoutPolicy
            {
                Timeout = TimeSpan.FromSeconds(2),
                TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
                WriteTimeoutResponse = context =>
                {
                    context.Response.ContentType = "application/problem+json";
                    var problem = new ProblemDetails
                    {
                        Status = StatusCodes.Status504GatewayTimeout,
                        Title = "Request timed out",
                        Detail = "The dashboard request exceeded its execution time budget.",
                        Instance = context.Request.Path,
                        Extensions =
                        {
                            ["errorCode"] = "request_timeout",
                            ["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier
                        }
                    };
                    return context.Response.WriteAsync(
                        JsonSerializer.Serialize(
                            problem,
                            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                }
            });
            options.AddPolicy("reader-navigation", new RequestTimeoutPolicy
            {
                Timeout = TimeSpan.FromSeconds(2),
                TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
                WriteTimeoutResponse = context =>
                {
                    context.Response.ContentType = "application/problem+json";
                    var problem = new ProblemDetails
                    {
                        Status = StatusCodes.Status504GatewayTimeout,
                        Title = "Request timed out",
                        Detail = "The reader navigation request exceeded its execution time budget.",
                        Instance = context.Request.Path,
                        Extensions =
                        {
                            ["errorCode"] = "request_timeout",
                            ["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier
                        }
                    };
                    return context.Response.WriteAsync(
                        JsonSerializer.Serialize(
                            problem,
                            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                }
            });
            options.AddPolicy("notifications", new RequestTimeoutPolicy
            {
                Timeout = TimeSpan.FromSeconds(2),
                TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
                WriteTimeoutResponse = context =>
                {
                    context.Response.ContentType = "application/problem+json";
                    context.Response.Headers.CacheControl = "private, no-store";
                    var problem = new ProblemDetails
                    {
                        Status = StatusCodes.Status504GatewayTimeout,
                        Title = "Request timed out",
                        Detail = "The Notifications request exceeded its execution time budget.",
                        Instance = context.Request.Path,
                        Extensions =
                        {
                            ["errorCode"] = "request_timeout",
                            ["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier
                        }
                    };
                    return context.Response.WriteAsync(
                        JsonSerializer.Serialize(problem, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                }
            });
        });
        services.AddOptions<NotificationRateLimitOptions>()
            .Bind(configuration.GetSection("RateLimits"))
            .Validate(options =>
                options.FeedPermitLimit > 0 && options.UnreadPermitLimit > 0 &&
                options.MarkOnePermitLimit > 0 && options.MarkAllPermitLimit > 0 &&
                options.WindowSeconds > 0 && options.MaxPartitions is >= 16 and <= 100_000 &&
                options.IdleEvictionSeconds >= options.WindowSeconds,
                "Notifications rate-limit configuration is invalid.")
            .ValidateOnStart();
        services.AddSingleton<NotificationsRateLimiter>();
        var cors = configuration.GetSection(CorsOptions.SectionName).Get<CorsOptions>() ?? new CorsOptions();
        if (cors.AllowedOrigins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            throw new InvalidOperationException("Cors:AllowedOrigins must contain only absolute HTTP or HTTPS origins.");
        }
        services.AddCors(options => options.AddPolicy(CorsOptions.LocalFrontendPolicy, policy =>
        {
            if (cors.AllowedOrigins.Length > 0)
            {
                policy.WithOrigins(cors.AllowedOrigins)
                    .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
                    .WithHeaders("Authorization", "Content-Type", "Accept", "Idempotency-Key", "If-Match")
                    .WithExposedHeaders("Retry-After", "ETag", "Idempotent-Replay")
                    .AllowCredentials();
            }
        }));
        if (!environment.IsDevelopment()) services.Configure<ForwardedHeadersOptions>(options =>
        {
            // ACA ingress overwrites X-Forwarded-Proto before the request reaches
            // the container. Its proxy CIDRs aren't a published stable contract,
            // so trust only that platform-owned field and never XFF/XFH.
            options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
        });
        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
            ?? throw new InvalidOperationException("JWT configuration is required.");
        if (string.IsNullOrWhiteSpace(jwt.Issuer))
            throw new InvalidOperationException("JWT issuer is required.");
        if (string.IsNullOrWhiteSpace(jwt.Audience))
            throw new InvalidOperationException("JWT audience is required.");
        if (jwt.SigningKey.Length < 32) throw new InvalidOperationException("JWT signing key must contain at least 32 characters.");
        if (!environment.IsDevelopment() && jwt.SigningKey.StartsWith("DEVELOPMENT_PLACEHOLDER", StringComparison.Ordinal))
            throw new InvalidOperationException("The development JWT signing key cannot be used outside Development.");
        if (jwt.AccessTokenMinutes < 1 || jwt.RefreshTokenDays < 1)
            throw new InvalidOperationException("JWT token lifetimes must be positive.");
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = jwt.Issuer,
                ValidateAudience = true, ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };
            options.Events = new JwtBearerEvents
            {
                OnChallenge = async context =>
                {
                    context.HandleResponse();
                    await WriteAuthenticationProblemAsync(context.HttpContext, StatusCodes.Status401Unauthorized,
                        "Unauthorized", "unauthorized", "Authentication is required to access this resource.");
                },
                OnForbidden = context => WriteAuthenticationProblemAsync(context.HttpContext, StatusCodes.Status403Forbidden,
                    "Forbidden", "forbidden", "Access to this resource is forbidden.")
            };
        });
        services.AddAuthorization(options =>
            options.AddPolicy("ModeratorOnly", policy => policy.RequireRole("MODERATOR")));
        var dashboardReadPermitLimit =
            configuration.GetValue<int?>("RateLimits:CreatorDashboardReadPermitLimit") ?? 30;
        if (dashboardReadPermitLimit < 1)
            throw new InvalidOperationException(
                "RateLimits:CreatorDashboardReadPermitLimit must be at least 1.");
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.ContentType = "application/problem+json";
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                var problem = new ProblemDetails
                {
                    Status = 429, Title = "Too many requests",
                    Detail = "Requests are temporarily rate limited.",
                    Instance = context.HttpContext.Request.Path,
                    Extensions = { ["errorCode"] = "rate_limit_exceeded" }
                };
                await context.HttpContext.Response.WriteAsync(
                    JsonSerializer.Serialize(problem, new JsonSerializerOptions(JsonSerializerDefaults.Web)), token);
            };
            static string Actor(HttpContext c) =>
                c.User.FindFirstValue("sub") ??
                c.Request.Cookies["nv_engagement"] ??
                c.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            options.AddPolicy("engagement-start", context =>
                RateLimitPartition.GetFixedWindowLimiter("start:" + Actor(context),
                    _ => new FixedWindowRateLimiterOptions
                    { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            options.AddPolicy("engagement-activity", context =>
                RateLimitPartition.GetFixedWindowLimiter("activity:" + Actor(context) + ":" + context.Request.RouteValues["sessionId"],
                    _ => new FixedWindowRateLimiterOptions
                    { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            options.AddPolicy("social-mutation", context =>
                RateLimitPartition.GetFixedWindowLimiter("social:" + Actor(context),
                    _ => new FixedWindowRateLimiterOptions
                    { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            options.AddPolicy("creator-dashboard-read", context =>
                RateLimitPartition.GetFixedWindowLimiter("creator-dashboard:" + Actor(context),
                    _ => new FixedWindowRateLimiterOptions
                    { PermitLimit = dashboardReadPermitLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            static TokenBucketRateLimiterOptions CommunityBucket(int permitLimit, int refillSeconds) => new()
            {
                TokenLimit = permitLimit,
                TokensPerPeriod = 1,
                ReplenishmentPeriod = TimeSpan.FromSeconds(refillSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            };
            static RateLimitPartition<string> CommunityPartition(
                HttpContext context, string policy, int permitLimit, int refillSeconds)
            {
                if (context.User.Identity?.IsAuthenticated != true)
                    return RateLimitPartition.GetNoLimiter($"{policy}:unauthenticated");
                var actor = context.User.FindFirstValue("sub")
                    ?? throw new UnauthorizedAccessException("The access token subject is invalid.");
                return RateLimitPartition.GetTokenBucketLimiter(
                    $"{policy}:{actor}", _ => CommunityBucket(permitLimit, refillSeconds));
            }
            var createLimit = configuration.GetValue<int?>("RateLimits:CommunityCreateTokenLimit") ?? 5;
            var createRefill = configuration.GetValue<int?>("RateLimits:CommunityCreateRefillSeconds") ?? 120;
            var editLimit = configuration.GetValue<int?>("RateLimits:CommunityEditTokenLimit") ?? 10;
            var editRefill = configuration.GetValue<int?>("RateLimits:CommunityEditRefillSeconds") ?? 60;
            var deleteLimit = configuration.GetValue<int?>("RateLimits:CommunityDeleteTokenLimit") ?? 10;
            var deleteRefill = configuration.GetValue<int?>("RateLimits:CommunityDeleteRefillSeconds") ?? 60;
            var likeLimit = configuration.GetValue<int?>("RateLimits:CommunityLikeTokenLimit") ?? 30;
            var likeRefill = configuration.GetValue<int?>("RateLimits:CommunityLikeRefillSeconds") ?? 12;
            var reportLimit = configuration.GetValue<int?>("RateLimits:CommunityReportTokenLimit") ?? 5;
            var reportRefill = configuration.GetValue<int?>("RateLimits:CommunityReportRefillSeconds") ?? 4320;
            if (new[] { createLimit, createRefill, editLimit, editRefill, deleteLimit, deleteRefill,
                    likeLimit, likeRefill, reportLimit, reportRefill }.Any(value => value < 1))
                throw new InvalidOperationException("Community rate-limit values must be positive.");
            options.AddPolicy("community-create", context =>
                CommunityPartition(context, "community-create", createLimit, createRefill));
            options.AddPolicy("community-edit", context =>
                CommunityPartition(context, "community-edit", editLimit, editRefill));
            options.AddPolicy("community-delete", context =>
                CommunityPartition(context, "community-delete", deleteLimit, deleteRefill));
            options.AddPolicy("community-like", context =>
                CommunityPartition(context, "community-like", likeLimit, likeRefill));
            options.AddPolicy("community-report", context =>
                CommunityPartition(context, "community-report", reportLimit, reportRefill));
        });

        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var errors = context.ModelState
                    .Where(entry => entry.Value?.Errors.Count > 0)
                    .ToDictionary(
                        entry => entry.Key,
                        entry => entry.Value!.Errors
                            .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage)
                                ? "The supplied value is invalid."
                                : error.ErrorMessage)
                            .ToArray());

                var problem = new ValidationProblemDetails(errors)
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Validation failed",
                    Detail = "One or more request values are invalid.",
                    Instance = context.HttpContext.Request.Path
                };

                problem.Extensions["errorCode"] = "validation_error";
                problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

                return new BadRequestObjectResult(problem);
            };
        });

        return services;
    }

    private static Task WriteAuthenticationProblemAsync(HttpContext context, int status, string title, string errorCode, string detail)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path,
            Extensions =
            {
                ["errorCode"] = errorCode,
                ["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier
            }
        };
        return context.Response.WriteAsync(
            JsonSerializer.Serialize(problem, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}

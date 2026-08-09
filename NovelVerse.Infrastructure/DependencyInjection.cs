using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Infrastructure.Authentication;
using NovelVerse.Infrastructure.Persistence;
using NovelVerse.Infrastructure.Queries;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Episode.Interfaces;
using NovelVerse.Application.Features.NovelContent.Interfaces;
using NovelVerse.Application.Features.Media;
using NovelVerse.Application.Features.Media.Interfaces;
using NovelVerse.Infrastructure.Storage;
using NovelVerse.Application.Features.ComicPages.Interfaces;
using NovelVerse.Application.Features.VideoContent.Interfaces;
using NovelVerse.Application.Features.ReaderState;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Social;
using NovelVerse.Application.Features.Engagement;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Application.Features.ReaderNavigation;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Infrastructure.Notifications;
using Microsoft.Extensions.Options;
using Npgsql;

namespace NovelVerse.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment = true)
    {
        services.AddScoped<IQuery, Query>();
        var connectionString = configuration.GetConnectionString("NovelVerse")
            ?? throw new InvalidOperationException("Connection string 'NovelVerse' is required.");
        var expectedRuntimeMaxPoolSize = configuration.GetValue<int?>("Deployment:ExpectedRuntimeMaxPoolSize");
        ValidateConnectionString(connectionString, isDevelopment, expectedRuntimeMaxPoolSize);
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString)
        {
            // Npgsql otherwise uses the full connection string as its metrics
            // pool name, which could disclose a password through telemetry.
            Name = "novelverse-runtime"
        };
        services.AddSingleton(dataSourceBuilder.Build());
        services.AddSingleton(provider => new NotificationSqlEvidenceInterceptor(
            provider.GetRequiredService<IOptions<NotificationProcessEvidenceOptions>>(),
            connectionString));
        services.AddDbContext<NovelVerseDbContext>((provider, options) => options
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>(),
                npgsql => npgsql.MigrationsAssembly(typeof(NovelVerseDbContext).Assembly.FullName))
            .AddInterceptors(provider.GetRequiredService<NotificationSqlEvidenceInterceptor>()));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddScoped<IUserQuery, UserQuery>();
        services.AddScoped<ILegalDocumentQuery, LegalDocumentQuery>();
        services.AddScoped<IUserLegalAcceptanceQuery, UserLegalAcceptanceQuery>();
        services.AddScoped<IRefreshTokenQuery, RefreshTokenQuery>();
        services.AddScoped<IIdentityUnitOfWork, IdentityUnitOfWork>();
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IStoryQuery, StoryQuery>();
        services.AddScoped<IStoryUnitOfWork, StoryUnitOfWork>();
        services.AddScoped<IEpisodeQuery, EpisodeQuery>();
        services.AddScoped<INovelContentQuery, NovelContentQuery>();
        services.Configure<MediaStorageOptions>(configuration.GetSection(MediaStorageOptions.SectionName));
        services.AddScoped<IMediaAssetQuery, MediaAssetQuery>();
        services.AddScoped<IMediaAssetUnitOfWork, MediaAssetUnitOfWork>();
        services.AddSingleton<IMediaStorage, LocalMediaStorage>();
        services.AddSingleton<IImageInspector, ImageSharpInspector>();
        services.AddScoped<IComicPageQuery, ComicPageQuery>();
        services.AddScoped<IVideoContentQuery, VideoContentQuery>();
        services.AddScoped<IReaderStateQuery, ReaderStateQuery>();
        services.AddScoped<IReaderStateUnitOfWork, ReaderStateUnitOfWork>();
        services.AddScoped<IModerationRepository, ModerationRepository>();
        services.AddScoped<ISocialEngagementService, SocialEngagementService>();
        services.AddScoped<ISocialPrivacyService, SocialPrivacyService>();
        services.AddScoped<IEngagementService, EngagementService>();
        services.AddScoped<IEngagementMaintenanceService, EngagementMaintenanceService>();
        services.AddScoped<ICreatorDashboardReadStore, CreatorDashboardReadStore>();
        services.AddScoped<ICreatorEpisodeNavigationReadStore, CreatorEpisodeNavigationReadStore>();
        services.AddScoped<ICommunityPersistence, CommunityPersistence>();
        services.AddScoped<ICommunityInteractionService, CommunityInteractionService>();
        services.AddSingleton<NotificationTelemetry>();
        services.AddSingleton<INotificationTelemetry>(provider =>
            provider.GetRequiredService<NotificationTelemetry>());
        services.AddSingleton<IValidateOptions<NotificationCursorOptions>, NotificationCursorOptionsValidator>();
        services.AddOptions<NotificationCursorOptions>()
            .Bind(configuration.GetSection(NotificationCursorOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<NotificationWorkerOptions>, NotificationWorkerOptionsValidator>();
        services.AddOptions<NotificationWorkerOptions>()
            .Bind(configuration.GetSection(NotificationWorkerOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<NotificationProcessEvidenceOptions>,
            NotificationProcessEvidenceOptionsValidator>();
        services.AddOptions<NotificationProcessEvidenceOptions>()
            .Bind(configuration.GetSection(NotificationProcessEvidenceOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<INotificationProcessEvidence>(provider => new NotificationProcessEvidence(
            provider.GetRequiredService<IOptions<NotificationProcessEvidenceOptions>>(),
            connectionString));
        services.AddSingleton<INotificationCursorCodec, NotificationCursorCodec>();
        services.AddScoped<INotificationOutboxWriter, NotificationOutboxWriter>();
        services.AddScoped<NotificationProducerSupport>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddSingleton<NotificationWorkerPerformanceDiagnostics>();
        services.AddScoped<INotificationWorkerStore, NotificationWorkerStore>();
        services.AddHostedService<NotificationWorkerHostedService>();
        services.AddSingleton(TimeProvider.System);

        return services;
    }

    private static void ValidateConnectionString(
        string connectionString,
        bool isDevelopment,
        int? expectedRuntimeMaxPoolSize)
    {
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException("Connection string 'NovelVerse' is invalid.", exception);
        }

        if (string.IsNullOrWhiteSpace(builder.Host) ||
            string.IsNullOrWhiteSpace(builder.Database) ||
            string.IsNullOrWhiteSpace(builder.Username))
        {
            throw new InvalidOperationException(
                "Connection string 'NovelVerse' must specify Host, Database, and Username.");
        }

        if (isDevelopment)
            return;

        if (string.IsNullOrWhiteSpace(builder.Password) ||
            builder.Password.Contains("REPLACE_WITH", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Connection string 'NovelVerse' must contain a deployed runtime credential outside Development.");
        }

        if (builder.SslMode != SslMode.VerifyFull)
        {
            throw new InvalidOperationException(
                "Connection string 'NovelVerse' must use SSL Mode=VerifyFull outside Development.");
        }

        if (expectedRuntimeMaxPoolSize is null or < 1)
        {
            throw new InvalidOperationException(
                "Deployment:ExpectedRuntimeMaxPoolSize is required outside Development.");
        }

        if (builder.MaxPoolSize != expectedRuntimeMaxPoolSize)
        {
            throw new InvalidOperationException(
                "Connection string 'NovelVerse' Maximum Pool Size does not match the deployment budget.");
        }
    }
}

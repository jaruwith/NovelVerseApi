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

namespace NovelVerse.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IQuery, Query>();
        var connectionString = configuration.GetConnectionString("NovelVerse")
            ?? throw new InvalidOperationException("Connection string 'NovelVerse' is required.");
        services.AddSingleton(provider => new NotificationSqlEvidenceInterceptor(
            provider.GetRequiredService<IOptions<NotificationProcessEvidenceOptions>>(),
            connectionString));
        services.AddDbContext<NovelVerseDbContext>((provider, options) => options
            .UseNpgsql(connectionString,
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
}

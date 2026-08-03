using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Story.Services;
using NovelVerse.Application.Features.Health.Interfaces;
using NovelVerse.Application.Features.Health.Services;
using NovelVerse.Application.Features.Chapter.Interfaces;
using NovelVerse.Application.Features.Chapter.Services;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Services;
using NovelVerse.Application.Features.Creator.Interfaces;
using NovelVerse.Application.Features.Creator.Services;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Services;
using NovelVerse.Application.Features.Advertisement.Interfaces;
using NovelVerse.Application.Features.Advertisement.Services;
using NovelVerse.Application.Features.Search.Interfaces;
using NovelVerse.Application.Features.Search.Services;
using NovelVerse.Application.Features.Membership.Interfaces;
using NovelVerse.Application.Features.Membership.Services;
using NovelVerse.Application.Features.Analytics.Interfaces;
using NovelVerse.Application.Features.Analytics.Services;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Services;
using NovelVerse.Application.Features.Episode.Interfaces;
using NovelVerse.Application.Features.Episode.Services;
using NovelVerse.Application.Features.NovelContent.Interfaces;
using NovelVerse.Application.Features.NovelContent.Services;
using NovelVerse.Application.Features.Media.Interfaces;
using NovelVerse.Application.Features.Media.Services;
using NovelVerse.Application.Features.ComicPages.Interfaces;
using NovelVerse.Application.Features.ComicPages.Services;
using NovelVerse.Application.Features.VideoContent.Interfaces;
using NovelVerse.Application.Features.VideoContent.Services;
using NovelVerse.Application.Features.ReaderState;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Application.Features.ReaderNavigation;

namespace NovelVerse.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IHealthService, HealthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ILegalDocumentService, LegalDocumentService>();
        services.AddScoped<IStoryService, StoryService>();
        services.AddScoped<IEpisodeService, EpisodeService>();
        services.AddScoped<INovelContentService, NovelContentService>();
        services.AddScoped<IMediaAssetService, MediaAssetService>();
        services.AddScoped<IComicPageService, ComicPageService>();
        services.AddScoped<IVideoContentService, VideoContentService>();
        services.AddScoped<IReaderStateService, ReaderStateService>();
        services.AddScoped<IChapterService, ChapterService>();
        services.AddScoped<ICommentService, CommentService>();
        services.AddSingleton<ICommentTextNormalizer, CommentTextNormalizer>();
        services.AddScoped<ICreatorService, CreatorService>();
        services.AddScoped<IModerationReportService, ModerationReportService>();
        services.AddScoped<IModerationActionService, ModerationActionService>();
        services.AddScoped<IAdvertisementService, AdvertisementService>();
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IMembershipService, MembershipService>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<GetCreatorDashboardQueryHandler>();
        services.AddScoped<GetCreatorEpisodeNavigationQueryHandler>();

        return services;
    }
}

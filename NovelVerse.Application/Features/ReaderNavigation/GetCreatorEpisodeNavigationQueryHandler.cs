using NovelVerse.Application.Common.Exceptions;

namespace NovelVerse.Application.Features.ReaderNavigation;

public sealed class GetCreatorEpisodeNavigationQueryHandler(
    ICreatorEpisodeNavigationReadStore readStore)
{
    public async Task<CreatorEpisodeNavigationResponse> HandleAsync(
        GetCreatorEpisodeNavigationQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var navigation = await readStore.GetAsync(
            query.CreatorSlug,
            query.StorySlug,
            query.EpisodeSlug,
            cancellationToken);

        return navigation ?? throw new NotFoundException("Episode was not found.");
    }
}

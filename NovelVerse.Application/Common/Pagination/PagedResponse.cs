namespace NovelVerse.Application.Common.Pagination;

public sealed record PagedResponse<T>
{
    public required IReadOnlyCollection<T> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required long TotalItems { get; init; }
    public required int TotalPages { get; init; }
    public required bool HasPreviousPage { get; init; }
    public required bool HasNextPage { get; init; }

    public static PagedResponse<T> Create(
        IReadOnlyCollection<T> items,
        int page,
        int pageSize,
        long totalItems)
    {
        var request = new PaginationRequest(page, pageSize);
        request.Validate();

        if (totalItems < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(totalItems));
        }

        var totalPages = totalItems == 0
            ? 0
            : checked((int)((totalItems + pageSize - 1) / pageSize));

        return new PagedResponse<T>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalItems = totalItems,
            TotalPages = totalPages,
            HasPreviousPage = page > 1,
            HasNextPage = page < totalPages
        };
    }
}

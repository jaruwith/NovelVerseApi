using NovelVerse.Application.Common.Exceptions;

namespace NovelVerse.Application.Common.Pagination;

public sealed record PaginationRequest(int Page = 1, int PageSize = 20)
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaximumPageSize = 100;

    public void Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (Page < 1)
        {
            errors[nameof(Page)] = ["Page must be at least 1."];
        }

        if (PageSize is < 1 or > MaximumPageSize)
        {
            errors[nameof(PageSize)] = [$"PageSize must be between 1 and {MaximumPageSize}."];
        }

        if (errors.Count > 0)
        {
            throw new ValidationException("One or more pagination values are invalid.", errors);
        }
    }
}

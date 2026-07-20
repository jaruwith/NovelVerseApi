using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Common.Pagination;

namespace NovelVerse.Api.Tests;

public sealed class PaginationTests
{
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void Validate_RejectsOutOfRangeValues(int page, int pageSize)
    {
        var request = new PaginationRequest(page, pageSize);

        Assert.Throws<ValidationException>(request.Validate);
    }

    [Fact]
    public void Create_CalculatesPaginationMetadata()
    {
        var response = PagedResponse<int>.Create([21, 22, 23], page: 2, pageSize: 20, totalItems: 43);

        Assert.Equal(2, response.Page);
        Assert.Equal(20, response.PageSize);
        Assert.Equal(43, response.TotalItems);
        Assert.Equal(3, response.TotalPages);
        Assert.True(response.HasPreviousPage);
        Assert.True(response.HasNextPage);
    }
}

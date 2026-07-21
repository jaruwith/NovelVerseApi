using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NovelVerse.Api.Middleware;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Api.Tests;

public sealed class ApiExceptionHandlerTests
{
    public static TheoryData<Exception, int, string> Mappings => new()
    {
        { new NotFoundException("Missing."), StatusCodes.Status404NotFound, "not_found" },
        { new ConflictException("Conflict."), StatusCodes.Status409Conflict, "conflict" },
        { new StoryStateConflictException("Invalid transition."), StatusCodes.Status409Conflict, "story_state_conflict" },
        { new ValidationException("Invalid."), StatusCodes.Status400BadRequest, "validation_error" },
        { new InvalidOperationException("Sensitive internal detail."), StatusCodes.Status500InternalServerError, "internal_server_error" }
    };

    [Theory]
    [MemberData(nameof(Mappings))]
    public async Task Handler_MapsExceptionToSafeProblemDetails(
        Exception exception,
        int expectedStatus,
        string expectedErrorCode)
    {
        var services = new ServiceCollection()
            .AddOptions()
            .AddProblemDetails()
            .BuildServiceProvider();
        var problemDetailsService = services.GetRequiredService<IProblemDetailsService>();
        var handler = new ApiExceptionHandler(problemDetailsService, NullLogger<ApiExceptionHandler>.Instance);
        var context = new DefaultHttpContext
        {
            RequestServices = services
        };
        context.Request.Path = "/api/v1/test";
        context.Response.Body = new MemoryStream();

        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        var root = document.RootElement;

        Assert.True(handled);
        Assert.Equal(expectedStatus, context.Response.StatusCode);
        Assert.Equal(expectedErrorCode, root.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));

        if (expectedStatus == StatusCodes.Status500InternalServerError)
        {
            Assert.DoesNotContain("Sensitive internal detail", root.GetRawText());
        }
    }
}

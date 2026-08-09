using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Api.Middleware;

public sealed class ApiExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, title, errorCode, detail) = exception switch
        {
            ValidationException validation => (
                StatusCodes.Status400BadRequest,
                "Validation failed",
                "validation_error",
                validation.Message),
            UnauthorizedAccessException => (
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "unauthorized",
                "Authentication is required to access this resource."),
            ForbiddenException forbidden => (
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "forbidden",
                forbidden.Message),
            NotFoundException notFound => (
                StatusCodes.Status404NotFound,
                "Resource not found",
                "not_found",
                notFound.Message),
            ConflictException conflict => (
                StatusCodes.Status409Conflict,
                "Conflict",
                "conflict",
                conflict.Message),
            StoryStateConflictException domainConflict => (
                StatusCodes.Status409Conflict,
                "Story state conflict",
                "story_state_conflict",
                domainConflict.Message),
            EpisodeStateConflictException episodeConflict => (
                StatusCodes.Status409Conflict,
                "Episode state conflict",
                "episode_state_conflict",
                episodeConflict.Message),
            CommentStateConflictException commentConflict => (
                StatusCodes.Status409Conflict,
                "Comment state conflict",
                "comment_state_conflict",
                commentConflict.Message),
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => (
                StatusCodes.Status413PayloadTooLarge,
                "Payload too large",
                "payload_too_large",
                "The request body exceeded the allowed size."),
            _ => (
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred",
                "internal_server_error",
                "The server encountered an unexpected condition.")
        };

        if (status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError("Unhandled exception {ExceptionType} while processing {RequestMethod} {EndpointName}",
                exception.GetType().Name,
                httpContext.Request.Method,
                httpContext.GetEndpoint()?.DisplayName ?? "unmatched_endpoint");
        }

        httpContext.Response.StatusCode = status;

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };

        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        if (exception is ValidationException { Errors.Count: > 0 } validationException)
        {
            problem.Extensions["errors"] = validationException.Errors;
        }

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        });
    }
}

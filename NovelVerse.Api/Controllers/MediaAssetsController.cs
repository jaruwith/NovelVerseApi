using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.Media.Interfaces;
using NovelVerse.Application.Features.Media.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Application.Common.Exceptions;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Route(ApiRoutes.Base + "/media-assets")]
public sealed class MediaAssetsController(IMediaAssetService service) : ControllerBase
{
    [Authorize, HttpPost]
    [Consumes("multipart/form-data")]
    [RequestFormLimits(MultipartBodyLengthLimit = 10_500_000)]
    [RequestSizeLimit(10_500_000)]
    public async Task<ActionResult<MediaAssetResponse>> Upload(
        IFormFile file, [FromForm] string purpose, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var result = await service.UploadAsync(User.GetUserId(), stream, file.Length,
            file.FileName, file.ContentType, ParsePurpose(purpose), ct);
        return CreatedAtAction(nameof(GetMetadata), new { mediaAssetId = result.Id }, result);
    }

    [Authorize, HttpGet("{mediaAssetId:guid}")]
    public async Task<ActionResult<MediaAssetResponse>> GetMetadata(Guid mediaAssetId, CancellationToken ct) =>
        Ok(await service.GetOwnedAsync(User.GetUserId(), mediaAssetId, ct));

    [Authorize, HttpDelete("{mediaAssetId:guid}")]
    public async Task<IActionResult> Delete(Guid mediaAssetId, CancellationToken ct)
    {
        await service.DeleteAsync(User.GetUserId(), mediaAssetId, ct);
        return NoContent();
    }

    [AllowAnonymous, HttpGet("{mediaAssetId:guid}/content")]
    [ResponseCache(Duration = 86400, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> Content(Guid mediaAssetId, CancellationToken ct)
    {
        var content = await service.GetContentAsync(mediaAssetId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "public,max-age=86400";
        return File(content.Stream, content.MimeType, enableRangeProcessing: true);
    }

    private static MediaAssetPurpose ParsePurpose(string value) => value switch
    {
        "NOVEL_CONTENT" => MediaAssetPurpose.NovelContent,
        "STORY_COVER" => MediaAssetPurpose.StoryCover,
        "USER_AVATAR" => MediaAssetPurpose.UserAvatar,
        "COMIC_PAGE" => MediaAssetPurpose.ComicPage,
        "VIDEO_THUMBNAIL" => MediaAssetPurpose.VideoThumbnail,
        _ => throw new ValidationException("Media upload is invalid.",
            new Dictionary<string, string[]> { ["purpose"] = ["The media purpose is unsupported."] })
    };
}

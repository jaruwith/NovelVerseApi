using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Media.Interfaces;
using SixLabors.ImageSharp;

namespace NovelVerse.Infrastructure.Storage;

public sealed class ImageSharpInspector : IImageInspector
{
    public async Task<InspectedImage> InspectAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            using var image = await Image.LoadAsync(stream, ct);
            var format = image.Metadata.DecodedImageFormat
                ?? throw Invalid();
            var mime = format.DefaultMimeType.ToLowerInvariant();
            var extension = mime switch
            {
                "image/jpeg" => "jpg",
                "image/png" => "png",
                "image/webp" => "webp",
                _ => throw Invalid("Only JPEG, PNG, and WebP images are supported.")
            };
            return new(mime, extension, image.Width, image.Height);
        }
        catch (ValidationException) { throw; }
        catch (UnknownImageFormatException) { throw Invalid(); }
        catch (InvalidImageContentException) { throw Invalid("The image is corrupted."); }
    }

    private static ValidationException Invalid(string message = "The file is not a valid supported image.") =>
        new("Media upload is invalid.", new Dictionary<string, string[]> { ["file"] = [message] });
}

namespace NovelVerse.Application.Features.Media.Interfaces;

public sealed record InspectedImage(string MimeType, string Extension, int Width, int Height);

public interface IImageInspector
{
    Task<InspectedImage> InspectAsync(Stream stream, CancellationToken ct);
}

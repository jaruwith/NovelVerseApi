using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Comment.DTO;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Requests;
using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Rules;

namespace NovelVerse.Application.Features.Comment.Services;

public sealed class CommentService(
    ICommunityPersistence persistence,
    ICommentTextNormalizer textNormalizer,
    TimeProvider clock) : ICommentService
{
    private const int DefaultPageSize = 20;
    private const int MaximumPageSize = 50;
    private const int MaximumResponseBytes = 256 * 1024;
    private static readonly Regex IdempotencyKeyPattern = new(
        "^[A-Za-z0-9._~-]{1,100}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public async Task<CommentPageResponse> ListRootsAsync(
        CommunityTargetIdentity target,
        Guid? viewerUserId,
        CommentSort sort,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ValidateTarget(target);
        ValidateOptionalViewer(viewerUserId);
        pageSize = ValidatePageSize(pageSize);
        var binding = CommentCursorCodec.TargetBinding(target);
        var position = CommentCursorCodec.Decode(cursor, binding, null, sort, pageSize);
        var data = await persistence.ListRootsAsync(
            target, viewerUserId, sort, position, pageSize + 1, cancellationToken);
        return BuildPage(data, binding, null, sort, pageSize);
    }

    public async Task<CommentPageResponse> ListRepliesAsync(
        Guid rootCommentId,
        Guid? viewerUserId,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (rootCommentId == Guid.Empty)
            throw Field("commentId", "CommentId must not be empty.");
        ValidateOptionalViewer(viewerUserId);
        pageSize = ValidatePageSize(pageSize);
        var binding = CommentCursorCodec.ReplyBinding(rootCommentId);
        var position = CommentCursorCodec.Decode(
            cursor, binding, rootCommentId, CommentSort.Oldest, pageSize);
        var data = await persistence.ListRepliesAsync(
            rootCommentId, viewerUserId, position, pageSize + 1, cancellationToken);
        return BuildPage(data, binding, rootCommentId, CommentSort.Oldest, pageSize);
    }

    public Task<CreateCommentResult> CreateRootAsync(
        Guid actorUserId,
        CommunityTargetIdentity target,
        CreateCommentRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        ValidateActor(actorUserId);
        ValidateTarget(target);
        ArgumentNullException.ThrowIfNull(request);
        var body = textNormalizer.NormalizeAndValidate(request.Body);
        var command = BuildCreateCommand(
            actorUserId, target, null, body, request.IsSpoiler, idempotencyKey);
        return persistence.CreateRootAsync(command, cancellationToken);
    }

    public Task<CreateCommentResult> CreateReplyAsync(
        Guid actorUserId,
        Guid rootCommentId,
        CreateCommentRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        ValidateActor(actorUserId);
        if (rootCommentId == Guid.Empty)
            throw Field("commentId", "CommentId must not be empty.");
        ArgumentNullException.ThrowIfNull(request);
        var body = textNormalizer.NormalizeAndValidate(request.Body);
        var command = BuildCreateCommand(
            actorUserId, null, rootCommentId, body, request.IsSpoiler, idempotencyKey);
        return persistence.CreateReplyAsync(command, cancellationToken);
    }

    public Task<CommentResponse> EditAsync(
        Guid actorUserId,
        Guid commentId,
        EditCommentRequest request,
        string ifMatch,
        CancellationToken cancellationToken)
    {
        ValidateActor(actorUserId);
        ArgumentNullException.ThrowIfNull(request);
        var expectedVersion = CommentEditTags.ParseRequired(ifMatch, commentId);
        var body = textNormalizer.NormalizeAndValidate(request.Body);
        return persistence.EditAsync(
            new CommunityEditCommand(
                commentId, actorUserId, expectedVersion, body,
                request.IsSpoiler, clock.GetUtcNow()),
            cancellationToken);
    }

    public Task DeleteAsync(
        Guid actorUserId,
        Guid commentId,
        string ifMatch,
        CancellationToken cancellationToken)
    {
        ValidateActor(actorUserId);
        var expectedVersion = CommentEditTags.ParseRequired(ifMatch, commentId);
        return persistence.DeleteAsync(
            new CommunityDeleteCommand(
                commentId, actorUserId, expectedVersion, clock.GetUtcNow()),
            cancellationToken);
    }

    private CommunityCreateCommand BuildCreateCommand(
        Guid actorUserId,
        CommunityTargetIdentity? target,
        Guid? parentCommentId,
        string body,
        bool isSpoiler,
        string idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) ||
            !IdempotencyKeyPattern.IsMatch(idempotencyKey))
        {
            throw Field(
                "Idempotency-Key",
                "Idempotency-Key is required and must contain 1-100 URL-safe opaque characters.");
        }

        var keyHash = SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey));
        var canonical = new StringBuilder(256 + body.Length)
            .Append("community-create-v1\n")
            .Append(actorUserId.ToString("D", CultureInfo.InvariantCulture)).Append('\n')
            .Append(parentCommentId is null ? "ROOT" : "REPLY").Append('\n');
        if (target is not null)
        {
            AppendPart(canonical, target.Kind.ToString());
            AppendPart(canonical, target.CreatorSlug);
            AppendPart(canonical, target.StorySlug);
            AppendPart(canonical, target.EpisodeSlug ?? string.Empty);
        }
        else
        {
            AppendPart(canonical, parentCommentId!.Value.ToString("D", CultureInfo.InvariantCulture));
        }
        AppendPart(canonical, body);
        canonical.Append(isSpoiler ? '1' : '0');
        var requestHash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()));

        return new CommunityCreateCommand(
            Guid.NewGuid(), actorUserId, target, parentCommentId, body, isSpoiler,
            keyHash, requestHash, clock.GetUtcNow());
    }

    private static void AppendPart(StringBuilder builder, string value) =>
        builder.Append(value.Length.ToString(CultureInfo.InvariantCulture))
            .Append(':').Append(value).Append('\n');

    private static CommentPageResponse BuildPage(
        CommunityPageData data,
        string binding,
        Guid? parentCommentId,
        CommentSort sort,
        int pageSize)
    {
        const int envelopeReserveBytes = 4 * 1024;
        var available = data.Items;
        var page = new List<CommentResponse>(Math.Min(pageSize, available.Count));
        var queryHasMore = available.Count > pageSize;
        var estimatedBytes = envelopeReserveBytes;

        foreach (var item in available.Take(pageSize))
        {
            var itemBytes = JsonSerializer.SerializeToUtf8Bytes(item).Length + 1;
            if (page.Count > 0 && estimatedBytes + itemBytes > MaximumResponseBytes)
                break;
            page.Add(item);
            estimatedBytes += itemBytes;
        }

        if (page.Count == 0)
            return new CommentPageResponse(data.Target, [], null, false, sort, pageSize);

        while (true)
        {
            var emittedAllFetchedPageItems = page.Count == Math.Min(pageSize, available.Count);
            var finalHasMore = !emittedAllFetchedPageItems || queryHasMore;
            var finalCursor = finalHasMore
                ? CommentCursorCodec.Encode(
                    binding, parentCommentId, sort, pageSize,
                    new CommentCursorPosition(page[^1].CreatedAt, page[^1].Id))
                : null;
            var response = new CommentPageResponse(
                data.Target, page.ToArray(), finalCursor, finalHasMore, sort, pageSize);
            if (JsonSerializer.SerializeToUtf8Bytes(response).Length <= MaximumResponseBytes)
                return response;
            page.RemoveAt(page.Count - 1);
            if (page.Count == 0)
                throw new InvalidOperationException("A single validated Comment exceeded the response-size budget.");
        }
    }

    private static int ValidatePageSize(int pageSize)
    {
        if (pageSize == 0)
            return DefaultPageSize;
        if (pageSize is < 1 or > MaximumPageSize)
            throw Field("pageSize", "PageSize must be between 1 and 50.");
        return pageSize;
    }

    private static void ValidateTarget(CommunityTargetIdentity target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(target.CreatorSlug) ||
            string.IsNullOrWhiteSpace(target.StorySlug) ||
            (target.Kind == CommunityTargetKind.Episode &&
             string.IsNullOrWhiteSpace(target.EpisodeSlug)) ||
            (target.Kind == CommunityTargetKind.Story && target.EpisodeSlug is not null))
        {
            throw Field("target", "The Community target is invalid.");
        }
    }

    private static void ValidateActor(Guid actorUserId)
    {
        if (actorUserId == Guid.Empty)
            throw new UnauthorizedAccessException("The authenticated account is unavailable.");
    }

    private static void ValidateOptionalViewer(Guid? viewerUserId)
    {
        if (viewerUserId == Guid.Empty)
            throw new UnauthorizedAccessException("The authenticated account is unavailable.");
    }

    private static ValidationException Field(string key, string message) =>
        new("Community input is invalid.",
            new Dictionary<string, string[]> { [key] = [message] });
}

public sealed class CommentTextNormalizer : ICommentTextNormalizer
{
    private const int MaximumScalars = 4_000;
    private const int MaximumLines = 40;

    public string NormalizeAndValidate(string? body)
    {
        if (body is null)
            throw Field("Comment body is required.");
        RejectIllFormedUtf16(body);

        var normalized = body
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace('\t', ' ')
            .Normalize(NormalizationForm.FormC)
            .Trim();

        if (normalized.Length == 0)
            throw Field("Comment body must contain meaningful text.");
        if (normalized.Count(character => character == '\n') + 1 > MaximumLines)
            throw Field("Comment body must not exceed 40 lines.");
        if (ContentTextRules.ContainsHtmlMarkup(normalized))
            throw Field("HTML tags are not allowed in Comment text.");

        var scalarCount = 0;
        var meaningful = false;
        foreach (var rune in normalized.EnumerateRunes())
        {
            scalarCount++;
            if (scalarCount > MaximumScalars)
                throw Field("Comment body must not exceed 4,000 Unicode scalar values.");

            var value = rune.Value;
            if (IsBidiControl(value))
                throw Field("Bidirectional formatting controls are not allowed.");

            var category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.Control && value != '\n')
                throw Field("Unsafe control characters are not allowed.");
            if (category == UnicodeCategory.Format && value is not (0x200C or 0x200D))
                throw Field("Unsafe formatting controls are not allowed.");
            if (!Rune.IsWhiteSpace(rune) && category is not UnicodeCategory.Control and not UnicodeCategory.Format)
                meaningful = true;
        }

        if (!meaningful)
            throw Field("Comment body must contain meaningful text.");
        return normalized;
    }

    private static void RejectIllFormedUtf16(string value)
    {
        var index = 0;
        while (index < value.Length)
        {
            var status = Rune.DecodeFromUtf16(value.AsSpan(index), out _, out var consumed);
            if (status != OperationStatus.Done)
                throw Field("Comment body contains ill-formed Unicode.");
            index += consumed;
        }
    }

    private static bool IsBidiControl(int value) =>
        value is 0x061C or 0x200E or 0x200F or
        >= 0x202A and <= 0x202E or
        >= 0x2066 and <= 0x2069;

    private static ValidationException Field(string message) =>
        new("Community input is invalid.",
            new Dictionary<string, string[]> { ["body"] = [message] });
}

public static class CommentEditTags
{
    private static readonly Regex Pattern = new(
        "^\\\"comment-(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})-v(?<version>[0-9]+)\\\"$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static string Format(Guid commentId, int version) =>
        $"\"comment-{commentId:D}-v{version.ToString(CultureInfo.InvariantCulture)}\"";

    public static int ParseRequired(string? value, Guid expectedCommentId)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw Field("If-Match is required.");
        var match = Pattern.Match(value);
        if (!match.Success ||
            !Guid.TryParseExact(match.Groups["id"].Value, "D", out var commentId) ||
            !int.TryParse(match.Groups["version"].Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var version) || version < 0)
        {
            throw Field("If-Match must contain one server-issued Comment editTag.");
        }
        if (commentId != expectedCommentId)
            throw new ConflictException("The Comment editTag does not match this Comment.");
        return version;
    }

    private static ValidationException Field(string message) =>
        new("Community precondition is invalid.",
            new Dictionary<string, string[]> { ["If-Match"] = [message] });
}

internal static class CommentCursorCodec
{
    private const int Version = 1;
    private static readonly JsonSerializerOptions CursorJson = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static string TargetBinding(CommunityTargetIdentity target)
    {
        var canonical = $"{target.Kind}\n{target.CreatorSlug}\n{target.StorySlug}\n{target.EpisodeSlug ?? string.Empty}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static string ReplyBinding(Guid rootCommentId) => $"REPLY:{rootCommentId:D}";

    public static string Encode(
        string binding,
        Guid? parentCommentId,
        CommentSort sort,
        int pageSize,
        CommentCursorPosition position)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new CursorPayload(
            Version, binding, parentCommentId, sort.ToString(), pageSize,
            position.CreatedAt, position.Id));
        return Convert.ToBase64String(json).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static CommentCursorPosition? Decode(
        string? cursor,
        string binding,
        Guid? parentCommentId,
        CommentSort sort,
        int pageSize)
    {
        if (string.IsNullOrWhiteSpace(cursor))
            return null;
        if (cursor.Length > 2_048 || cursor.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
            throw InvalidCursor();

        try
        {
            var encoded = cursor.Replace('-', '+').Replace('_', '/');
            encoded += (encoded.Length % 4) switch { 2 => "==", 3 => "=", 0 => "", _ => throw InvalidCursor() };
            var decoded = Convert.FromBase64String(encoded);
            var canonical = Convert.ToBase64String(decoded).TrimEnd('=')
                .Replace('+', '-').Replace('/', '_');
            if (!string.Equals(canonical, cursor, StringComparison.Ordinal))
                throw InvalidCursor();
            var payload = JsonSerializer.Deserialize<CursorPayload>(decoded, CursorJson) ?? throw InvalidCursor();
            if (payload.Version != Version ||
                !string.Equals(payload.Binding, binding, StringComparison.Ordinal) ||
                payload.ParentCommentId != parentCommentId ||
                !string.Equals(payload.Sort, sort.ToString(), StringComparison.Ordinal) ||
                payload.PageSize != pageSize ||
                payload.Id == Guid.Empty ||
                payload.CreatedAt.Offset != TimeSpan.Zero)
            {
                throw InvalidCursor();
            }
            return new CommentCursorPosition(payload.CreatedAt, payload.Id);
        }
        catch (ValidationException)
        {
            throw;
        }
        catch (Exception exception) when (exception is FormatException or JsonException or ArgumentException)
        {
            throw InvalidCursor();
        }
    }

    private static ValidationException InvalidCursor() =>
        new("Community cursor is invalid.",
            new Dictionary<string, string[]> { ["cursor"] = ["Cursor is malformed or does not belong to this query."] });

    private sealed record CursorPayload(
        int Version,
        string Binding,
        Guid? ParentCommentId,
        string Sort,
        int PageSize,
        DateTimeOffset CreatedAt,
        Guid Id);
}

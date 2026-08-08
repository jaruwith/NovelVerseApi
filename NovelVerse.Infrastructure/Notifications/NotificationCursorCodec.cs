using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Notifications;

namespace NovelVerse.Infrastructure.Notifications;

public sealed class NotificationCursorOptions
{
    public const string SectionName = "Notifications:Cursor";
    public string CurrentKeyId { get; set; } = string.Empty;
    public string CurrentKeyBase64 { get; set; } = string.Empty;
    public Dictionary<string, string> PreviousKeys { get; set; } = new(StringComparer.Ordinal);
}

internal sealed partial class NotificationCursorOptionsValidator : IValidateOptions<NotificationCursorOptions>
{
    public ValidateOptionsResult Validate(string? name, NotificationCursorOptions options)
    {
        if (!KeyId().IsMatch(options.CurrentKeyId))
            return ValidateOptionsResult.Fail("Notifications cursor current key ID is invalid.");
        if (!TryKey(options.CurrentKeyBase64, out _))
            return ValidateOptionsResult.Fail("Notifications cursor current key must be canonical Base64 containing at least 32 bytes.");
        if (options.PreviousKeys.Count > 3)
            return ValidateOptionsResult.Fail("Notifications cursor accepts at most three previous keys.");
        foreach (var (keyId, key) in options.PreviousKeys)
            if (!KeyId().IsMatch(keyId) || keyId == options.CurrentKeyId || !TryKey(key, out _))
                return ValidateOptionsResult.Fail("A Notifications cursor previous key is invalid.");
        return ValidateOptionsResult.Success;
    }

    internal static bool TryKey(string value, out byte[] key)
    {
        key = [];
        try
        {
            key = Convert.FromBase64String(value);
            return key.Length >= 32 && Convert.ToBase64String(key) == value;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyId();
}

public sealed class NotificationCursorCodec : INotificationCursorCodec
{
    private const int MacLength = 32;
    private readonly string _currentKeyId;
    private readonly IReadOnlyDictionary<string, byte[]> _keys;
    private readonly INotificationTelemetry _telemetry;

    public NotificationCursorCodec(
        IOptions<NotificationCursorOptions> options,
        INotificationTelemetry telemetry)
    {
        var value = options.Value;
        _currentKeyId = value.CurrentKeyId;
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (!NotificationCursorOptionsValidator.TryKey(value.CurrentKeyBase64, out var current))
            throw new InvalidOperationException("Notifications cursor key configuration is invalid.");
        keys.Add(value.CurrentKeyId, current);
        foreach (var (keyId, encoded) in value.PreviousKeys)
        {
            if (!NotificationCursorOptionsValidator.TryKey(encoded, out var key))
                throw new InvalidOperationException("Notifications cursor key configuration is invalid.");
            keys.Add(keyId, key);
        }
        _keys = keys;
        _telemetry = telemetry;
    }

    public string Encode(
        Guid recipientUserId,
        NotificationFeedFilter filter,
        int pageSize,
        NotificationCursorPosition position)
    {
        if (recipientUserId == Guid.Empty || position.Id == Guid.Empty || pageSize is < 1 or > 50)
            throw CursorError("invalid_input");
        if (position.CreatedAt.Offset != TimeSpan.Zero)
            throw CursorError("invalid_timestamp");

        var master = _keys[_currentKeyId];
        var payload = CanonicalPayload(
            _currentKeyId,
            filter,
            pageSize,
            position.CreatedAt,
            position.Id,
            RecipientBinding(master, recipientUserId));
        var mac = HMACSHA256.HashData(Derive(master, "novelverse.notifications.cursor-mac.v1"), payload);
        var envelope = new byte[payload.Length + mac.Length];
        payload.CopyTo(envelope, 0);
        mac.CopyTo(envelope, payload.Length);
        return Base64UrlEncode(envelope);
    }

    public NotificationCursorPosition Decode(
        string cursor,
        Guid recipientUserId,
        NotificationFeedFilter filter,
        int pageSize)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cursor) || recipientUserId == Guid.Empty || pageSize is < 1 or > 50)
                throw CursorError("malformed");
            var envelope = Base64UrlDecodeCanonical(cursor);
            if (envelope.Length <= MacLength)
                throw CursorError("malformed");
            var payload = envelope.AsSpan(0, envelope.Length - MacLength).ToArray();
            var suppliedMac = envelope.AsSpan(envelope.Length - MacLength, MacLength);

            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 7)
                throw CursorError("malformed");
            var version = RequiredInt(root, "v");
            var keyId = RequiredString(root, "k");
            var encodedFilter = RequiredString(root, "f");
            var encodedPageSize = RequiredInt(root, "s");
            var timestamp = RequiredString(root, "t");
            var idText = RequiredString(root, "i");
            var binding = RequiredString(root, "r");

            if (version != 1) throw CursorError("unsupported_version");
            if (!_keys.TryGetValue(keyId, out var master)) throw CursorError("unknown_key");
            var expectedMac = HMACSHA256.HashData(Derive(master, "novelverse.notifications.cursor-mac.v1"), payload);
            if (!CryptographicOperations.FixedTimeEquals(suppliedMac, expectedMac))
                throw CursorError("invalid_mac");

            var expectedFilter = filter == NotificationFeedFilter.All ? "ALL" : "UNREAD";
            if (encodedFilter != expectedFilter) throw CursorError("wrong_filter");
            if (encodedPageSize != pageSize) throw CursorError("wrong_page_size");
            var expectedBinding = RecipientBinding(master, recipientUserId);
            var suppliedBinding = Base64UrlDecodeCanonical(binding);
            if (!CryptographicOperations.FixedTimeEquals(suppliedBinding, expectedBinding))
                throw CursorError("wrong_recipient");
            if (!DateTimeOffset.TryParseExact(
                    timestamp,
                    "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var createdAt) || createdAt.Offset != TimeSpan.Zero)
                throw CursorError("invalid_timestamp");
            if (!Guid.TryParseExact(idText, "N", out var id) || id == Guid.Empty)
                throw CursorError("invalid_id");

            var canonical = CanonicalPayload(keyId, filter, pageSize, createdAt, id, expectedBinding);
            if (!payload.AsSpan().SequenceEqual(canonical))
                throw CursorError("noncanonical");
            return new NotificationCursorPosition(createdAt, id);
        }
        catch (ValidationException)
        {
            throw;
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException)
        {
            throw CursorError("malformed");
        }
    }

    private static byte[] CanonicalPayload(
        string keyId,
        NotificationFeedFilter filter,
        int pageSize,
        DateTimeOffset createdAt,
        Guid id,
        byte[] binding)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", 1);
            writer.WriteString("k", keyId);
            writer.WriteString("f", filter == NotificationFeedFilter.All ? "ALL" : "UNREAD");
            writer.WriteNumber("s", pageSize);
            writer.WriteString("t", createdAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture));
            writer.WriteString("i", id.ToString("N"));
            writer.WriteString("r", Base64UrlEncode(binding));
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static byte[] RecipientBinding(byte[] master, Guid recipientUserId)
    {
        Span<byte> userBytes = stackalloc byte[16];
        recipientUserId.TryWriteBytes(userBytes, bigEndian: true, out _);
        return HMACSHA256.HashData(Derive(master, "novelverse.notifications.recipient-binding.v1"), userBytes);
    }

    private static byte[] Derive(byte[] master, string label) =>
        HMACSHA256.HashData(master, Encoding.UTF8.GetBytes(label));

    private int RequiredInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result)
            ? result
            : throw CursorError("malformed");

    private string RequiredString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? throw CursorError("malformed")
            : throw CursorError("malformed");

    private static string Base64UrlEncode(ReadOnlySpan<byte> value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecodeCanonical(string value)
    {
        if (value.Length == 0 || value.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
            throw new FormatException();
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 += new string('=', (4 - base64.Length % 4) % 4);
        var bytes = Convert.FromBase64String(base64);
        if (Base64UrlEncode(bytes) != value) throw new FormatException();
        return bytes;
    }

    private ValidationException CursorError(string reason)
    {
        _telemetry.RecordCursorFailure(reason);
        return new ValidationException(
            "The Notifications cursor is invalid.",
            new Dictionary<string, string[]> { ["cursor"] = ["The cursor is invalid for this request."] });
    }
}

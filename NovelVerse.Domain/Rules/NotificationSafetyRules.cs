using System.Globalization;
using System.Text;

namespace NovelVerse.Domain.Rules;

public static class NotificationSafetyRules
{
    private static readonly HashSet<int> ForbiddenBidiCodePoints =
    [
        0x061C, 0x200E, 0x200F, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E,
        0x2066, 0x2067, 0x2068, 0x2069
    ];

    public static string? NormalizeOptionalPlainText(string? value, int maximumScalars, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().Normalize(NormalizationForm.FormC);
        var scalarCount = 0;
        foreach (var rune in normalized.EnumerateRunes())
        {
            scalarCount++;
            var category = Rune.GetUnicodeCategory(rune);
            if (ForbiddenBidiCodePoints.Contains(rune.Value) ||
                category is UnicodeCategory.Control or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse)
                throw new ArgumentException("Notification text contains disallowed characters.", parameterName);
        }
        if (scalarCount > maximumScalars)
            throw new ArgumentException($"Notification text cannot exceed {maximumScalars} Unicode scalars.", parameterName);
        return normalized;
    }

    public static void RequireUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
            throw new ArgumentException("Notification timestamps must use UTC.", parameterName);
    }

    public static void RequireSha256(byte[] value, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != 32)
            throw new ArgumentException("Notification semantic hashes must contain exactly 32 bytes.", parameterName);
    }
}

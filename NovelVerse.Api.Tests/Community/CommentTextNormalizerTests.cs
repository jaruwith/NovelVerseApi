using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Comment.Services;

namespace NovelVerse.Api.Tests.Community;

public sealed class CommentTextNormalizerTests
{
    private readonly CommentTextNormalizer _normalizer = new();

    [Fact]
    public void NormalizesNewlinesTabsWhitespaceAndNfc()
    {
        var result = _normalizer.NormalizeAndValidate("  Cafe\u0301\tไทย\r\n🙂  ");
        Assert.Equal("Café ไทย\n🙂", result);
        Assert.True(result.IsNormalized());
    }

    [Fact]
    public void AllowsEmojiAstralTextAndEncodedMarkup()
    {
        Assert.Equal("ไทย 🙂 𐐷 &lt;script&gt;", _normalizer.NormalizeAndValidate("ไทย 🙂 𐐷 &lt;script&gt;"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("hello <b>world</b>")]
    [InlineData("safe\u202Eevil")]
    [InlineData("safe\u0000evil")]
    [InlineData("safe\u0085evil")]
    public void RejectsUnsafeOrMeaninglessBodies(string body) =>
        Assert.Throws<ValidationException>(() => _normalizer.NormalizeAndValidate(body));

    [Fact]
    public void RejectsLoneSurrogate() =>
        Assert.Throws<ValidationException>(() => _normalizer.NormalizeAndValidate("broken \uD800"));

    [Fact]
    public void CountsUnicodeScalarsRatherThanUtf16CodeUnits()
    {
        var fourThousand = string.Concat(Enumerable.Repeat("🙂", 4_000));
        Assert.Equal(fourThousand, _normalizer.NormalizeAndValidate(fourThousand));
        Assert.Throws<ValidationException>(() =>
            _normalizer.NormalizeAndValidate(string.Concat(Enumerable.Repeat("🙂", 4_001))));
    }

    [Fact]
    public void EnforcesFortyNormalizedLines()
    {
        Assert.Equal(40, _normalizer.NormalizeAndValidate(string.Join('\n', Enumerable.Repeat("x", 40))).Split('\n').Length);
        Assert.Throws<ValidationException>(() =>
            _normalizer.NormalizeAndValidate(string.Join('\n', Enumerable.Repeat("x", 41))));
    }
}

using System.Text;
using System.Text.RegularExpressions;
namespace NovelVerse.Application.Features.Story.Services;
public static partial class SlugGenerator
{
    public static string Generate(string value)
    {
        var text=value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormKC); var sb=new StringBuilder(); var separator=false;
        foreach(var c in text) { if(char.IsLetterOrDigit(c) || c is >= '\u0E00' and <= '\u0E7F') { if(separator&&sb.Length>0) sb.Append('-'); sb.Append(c); separator=false; } else separator=true; }
        return sb.ToString().Trim('-');
    }
    public static bool IsValid(string value) => !string.IsNullOrEmpty(value) && Valid().IsMatch(value);
    [GeneratedRegex("^[\\p{Ll}\\p{Lo}\\p{Nd}\\u0E00-\\u0E7F]+(?:-[\\p{Ll}\\p{Lo}\\p{Nd}\\u0E00-\\u0E7F]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Valid();
}

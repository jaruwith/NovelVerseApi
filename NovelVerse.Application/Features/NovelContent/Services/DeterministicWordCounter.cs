using System.Globalization;
using System.Text;

namespace NovelVerse.Application.Features.NovelContent.Services;

public static class DeterministicWordCounter
{
    public static int Count(string text)
    {
        var count = 0;
        var inNonThaiWord = false;
        foreach (var rune in text.EnumerateRunes())
        {
            var value = rune.Value;
            var category = Rune.GetUnicodeCategory(rune);
            var isThai = value is >= 0x0E00 and <= 0x0E7F;
            var isWord = category is UnicodeCategory.UppercaseLetter or
                UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
                UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or
                UnicodeCategory.DecimalDigitNumber;
            if (isThai)
            {
                inNonThaiWord = false;
                if (isWord) count++;
            }
            else if (isWord)
            {
                if (!inNonThaiWord) count++;
                inNonThaiWord = true;
            }
            else if (category != UnicodeCategory.NonSpacingMark &&
                     category != UnicodeCategory.SpacingCombiningMark)
            {
                inNonThaiWord = false;
            }
        }
        return count;
    }
}

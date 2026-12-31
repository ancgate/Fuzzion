using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Fuzzion.PreProcess;

// Unicode-aware cleanup (plan items #31 and #32).
public static partial class StringPreprocessor
{
    private static readonly Dictionary<char, string> NonDecomposingLetters = new()
    {
        ['ß'] = "ss", ['ẞ'] = "SS",
        ['æ'] = "ae", ['Æ'] = "Ae",
        ['œ'] = "oe", ['Œ'] = "Oe",
        ['ø'] = "o", ['Ø'] = "O",
        ['ł'] = "l", ['Ł'] = "L",
        ['đ'] = "d", ['Đ'] = "D",
        ['þ'] = "th", ['Þ'] = "Th",
        ['ı'] = "i",
    };

    /// <summary>
    /// Like <see cref="Full"/>, but works on whole characters and matches RapidFuzz's
    /// <c>utils.default_process</c> (RapidFuzz 4): letters and all numbers (including
    /// <c>²</c>, <c>½</c>, <c>Ⅻ</c>) are kept, characters outside the Basic Multilingual Plane
    /// (emoji, rare CJK) are handled as one character instead of two halves, everything
    /// else (punctuation, <c>_</c>, combining accents, emoji) becomes a space, spaces are
    /// trimmed, and the result is lowercased as Python's <c>str.lower</c> does it:
    /// <c>İ</c> becomes <c>i</c> followed by a combining dot (U+0307), and <c>Σ</c> becomes
    /// the final form <c>ς</c> at the end of a word (<c>"ΟΔΥΣΣΕΥΣ"</c> → <c>"οδυσσευς"</c>).
    /// On .NET Framework, letters outside the BMP are kept but not lowercased.
    /// </summary>
    public static Func<string, string> FullUnicode { get; } = FullUnicodeImpl;

    /// <summary>
    /// Removes accents and other combining marks: <c>"Crème Brûlée"</c> → <c>"Creme Brulee"</c>.
    /// Text is decomposed (Unicode NFD), the marks are dropped and the rest is recomposed
    /// (NFC). Letters that have no decomposition are spelled out:
    /// <c>ß→ss</c>, <c>æ→ae</c>, <c>œ→oe</c>, <c>ø→o</c>, <c>ł→l</c>, <c>đ→d</c>, <c>þ→th</c>
    /// (and their capitals). Case and everything else are left unchanged.
    /// </summary>
    public static Func<string, string> RemoveDiacritics { get; } = RemoveDiacriticsImpl;

    /// <summary>
    /// Chains cleanup steps, applied left to right; for example
    /// <c>Compose(RemoveDiacritics, Full)</c> removes accents, then lowercases and strips punctuation.
    /// </summary>
    public static Func<string, string> Compose(params Func<string, string>[] steps)
    {
        if (steps == null) throw new ArgumentNullException(nameof(steps));
        foreach (var step in steps)
        {
            if (step == null) throw new ArgumentException("Steps must not be null.", nameof(steps));
        }

        var copy = (Func<string, string>[])steps.Clone();
        return input =>
        {
            foreach (var step in copy)
            {
                input = step(input);
            }

            return input;
        };
    }

    private static string FullUnicodeImpl(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        // As RapidFuzz: first turn everything that is not a letter or number into a space and
        // trim, then lowercase. The order matters for the final sigma, which depends on the
        // characters next to it: "ΑΣ.Β" gives "ας β", because the "." is already a space.
        var kept = new StringBuilder(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            var isPair = char.IsSurrogatePair(input, i);
            if (IsAlphanumeric(CharUnicodeInfo.GetUnicodeCategory(input, i)))
            {
                kept.Append(input[i]);
                if (isPair)
                {
                    kept.Append(input[i + 1]);
                }
            }
            else
            {
                kept.Append(' ');
            }

            if (isPair)
            {
                i++;
            }
        }

        var text = kept.ToString().Trim(' ');
        var result = new StringBuilder(text.Length + 1);
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsSurrogatePair(text, i))
            {
                AppendLowerPair(result, text, i);
                i++;
                continue;
            }

            switch (text[i])
            {
                case '\u0130':
                    // İ: Python's str.lower gives "i" plus a combining dot above; .NET's
                    // invariant casing would leave it unchanged.
                    result.Append("i\u0307");
                    break;
                case '\u03A3':
                    result.Append(IsFinalSigma(text, i) ? '\u03C2' : '\u03C3');
                    break;
                default:
                    result.Append(LowerInvariant(text[i]));
                    break;
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Unicode's Final_Sigma condition, as Python's <c>str.lower</c> applies it: the Σ at
    /// <paramref name="index"/> follows a cased letter and is not followed by one. Modifier
    /// letters (category Lm, "case-ignorable") are skipped on both sides.
    /// </summary>
    private static bool IsFinalSigma(string text, int index)
    {
        var casedBefore = false;
        for (var j = index - 1; j >= 0; j--)
        {
            if (char.IsLowSurrogate(text[j]) && j > 0 && char.IsHighSurrogate(text[j - 1]))
            {
                j--;
            }

            if (CharUnicodeInfo.GetUnicodeCategory(text, j) != UnicodeCategory.ModifierLetter)
            {
                casedBefore = IsCased(text, j);
                break;
            }
        }

        if (!casedBefore)
        {
            return false;
        }

        for (var j = index + 1; j < text.Length; j++)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(text, j) != UnicodeCategory.ModifierLetter)
            {
                return !IsCased(text, j);
            }

            if (char.IsSurrogatePair(text, j))
            {
                j++;
            }
        }

        return true;
    }

    /// <summary>
    /// Unicode's Cased property for a letter or number that survived the cleanup: upper,
    /// lower and title case letters, plus ª, º and the Roman numerals (Other_Lowercase /
    /// Other_Uppercase). The other characters with those properties are modifier letters,
    /// which <see cref="IsFinalSigma"/> skips, as Python does.
    /// </summary>
    private static bool IsCased(string text, int index) =>
        CharUnicodeInfo.GetUnicodeCategory(text, index) is UnicodeCategory.UppercaseLetter
            or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
        || text[index] is '\u00AA' or '\u00BA' or >= '\u2160' and <= '\u217F';

    /// <summary>
    /// Unicode's simple lowercase mapping for one BMP character. Some runtimes (for example
    /// Mono) leave the title-case letters (category Lt) unchanged; RapidFuzz maps all of
    /// them. (U+0130 İ and U+03A3 Σ are handled by the caller.)
    /// </summary>
    internal static char LowerInvariant(char c)
    {
        if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.TitlecaseLetter)
        {
            switch (c)
            {
                case '\u01C5': return '\u01C6'; // ǅ → ǆ
                case '\u01C8': return '\u01C9'; // ǈ → ǉ
                case '\u01CB': return '\u01CC'; // ǋ → ǌ
                case '\u01F2': return '\u01F3'; // ǲ → ǳ
                case '\u1FBC': return '\u1FB3';
                case '\u1FCC': return '\u1FC3';
                case '\u1FFC': return '\u1FF3';
            }

            // Greek letters with prosgegrammeni: U+1F88-1F8F, 1F98-1F9F, 1FA8-1FAF map 8 lower.
            if (c is >= '\u1F88' and <= '\u1F8F' or >= '\u1F98' and <= '\u1F9F' or >= '\u1FA8' and <= '\u1FAF')
            {
                return (char)(c - 8);
            }
        }

        return char.ToLowerInvariant(c);
    }

    private static void AppendLowerPair(StringBuilder result, string input, int index)
    {
#if NETCOREAPP3_0_OR_GREATER
        var rune = System.Text.Rune.ToLowerInvariant(new System.Text.Rune(input[index], input[index + 1]));
        Span<char> buffer = stackalloc char[2];
        var written = rune.EncodeToUtf16(buffer);
        result.Append(buffer.Slice(0, written).ToString());
#else
        result.Append(input, index, 2);
#endif
    }

    /// <summary>Python's <c>str.isalnum</c>: letters plus decimal, letter and other numbers.</summary>
    private static bool IsAlphanumeric(UnicodeCategory category) => category switch
    {
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter => true,
        UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber => true,
        _ => false,
    };

    private static string RemoveDiacriticsImpl(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input ?? string.Empty;
        }

        var decomposed = input.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (NonDecomposingLetters.TryGetValue(c, out var replacement))
            {
                result.Append(replacement);
            }
            else
            {
                result.Append(c);
            }
        }

        return result.ToString().Normalize(NormalizationForm.FormC);
    }
}

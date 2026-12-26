using System.Text.RegularExpressions;

namespace PulsaTranscript;

/// <summary>
/// Decides whether a proposed correction of one cue may be applied. A speech-recognition error sounds like
/// the words that were said, so a correction must too: the cue is diffed word by word, and every changed
/// stretch has to be close to what it replaces — compared letter by letter, with Hangul syllables split into
/// their jamo so <c>김인수 → 김민수</c> counts as the one-letter slip it is. Re-spacing alone always passes.
/// Words that appear from nothing (an insertion), vanish (a deletion) or replace a stretch they do not sound
/// like are rejected — that is what a model pulled in by a glossary or by its own guess looks like.
/// <para>
/// Sounding alike is not enough where one letter turns the meaning around. A correction that changes a number
/// (<c>1,200 → 1,300</c>) or whether the sentence says no (<c>있습니다 → 없습니다</c>, <c>can → can't</c>) is rejected however
/// close it sounds: nothing in the text says which of the two was spoken, so a person decides.
/// </para>
/// </summary>
public sealed partial class CorrectionGate
{
    /// <summary>Minimum similarity (0–1) between a changed stretch and its replacement. Default 0.6.</summary>
    public double MinimumSimilarity { get; init; } = 0.6;

    public bool Accepts(string original, string refined)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(refined);
        if (string.Equals(original, refined, StringComparison.Ordinal)) return true;
        if (string.Equals(Squash(original), Squash(refined), StringComparison.Ordinal)) return true;
        if (!KeepsNumbers(original, refined)) return false;
        if (Negations(original) != Negations(refined)) return false;

        var a = Words(original);
        var b = Words(refined);
        foreach (var (from, to) in ChangedStretches(a, b))
        {
            var left = Squash(string.Concat(from));
            var right = Squash(string.Concat(to));
            if (left.Length == 0 || right.Length == 0) return false;
            if (Similarity(left, right) < MinimumSimilarity) return false;
        }
        return true;
    }

    private const string DigitNames = "영일이삼사오육칠팔구";

    /// <summary>
    /// The same digits in the same order — re-grouping (<c>311일 → 3월 11일</c>, <c>3000 → 3,000</c>) keeps them. A digit may also
    /// become the syllable it is read as (<c>출시 1은 → 출시일은</c>): the recogniser wrote a sound as a number, and the sound stays.
    /// </summary>
    private static bool KeepsNumbers(string original, string refined) =>
        string.Equals(Digits(original), Digits(refined), StringComparison.Ordinal)
        || string.Equals(ReadOut(original), ReadOut(refined), StringComparison.Ordinal);

    /// <summary>The digits of a text, with a decimal point kept where it separates two of them.</summary>
    private static string Digits(string text) => string.Concat(text.Where((c, i) =>
        char.IsAsciiDigit(c)
        || (c == '.' && i > 0 && i < text.Length - 1 && char.IsAsciiDigit(text[i - 1]) && char.IsAsciiDigit(text[i + 1]))));

    private static string ReadOut(string text) =>
        string.Concat(Squash(text).Select(c => char.IsAsciiDigit(c) ? DigitNames[c - '0'] : c));

    /// <summary>How often a text says no, in Korean or English.</summary>
    private static int Negations(string text) => NegationPattern().Count(text);

    [GeneratedRegex(@"않|없|못|아니|(?<!\w)안(?=\s)|\b(?:not|no|never|cannot|without)\b|n['’]t\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NegationPattern();

    private static string[] Words(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static string Squash(string text) =>
        string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

    /// <summary>The stretches between the words the two versions share (longest common subsequence).</summary>
    private static IEnumerable<(string[] From, string[] To)> ChangedStretches(string[] a, string[] b)
    {
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        int x = 0, y = 0, startX = 0, startY = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y])
            {
                if (x > startX || y > startY) yield return (a[startX..x], b[startY..y]);
                x++; y++;
                startX = x; startY = y;
            }
            else if (y < b.Length && (x == a.Length || lcs[x, y + 1] >= lcs[x + 1, y])) y++;
            else x++;
        }
        if (x > startX || y > startY) yield return (a[startX..x], b[startY..y]);
    }

    private static double Similarity(string left, string right)
    {
        var p = Letters(left);
        var q = Letters(right);
        var longest = Math.Max(p.Count, q.Count);
        return longest == 0 ? 1 : 1 - (double)Levenshtein(p, q) / longest;
    }

    /// <summary>Letters to compare: a Hangul syllable becomes its lead, vowel and (if any) tail jamo.</summary>
    private static List<int> Letters(string text)
    {
        var letters = new List<int>(text.Length * 2);
        foreach (var c in text)
        {
            if (c is >= '가' and <= '힣')
            {
                var index = c - 0xAC00;
                letters.Add(0x1100 + index / 588);
                letters.Add(0x1161 + index % 588 / 28);
                if (index % 28 != 0) letters.Add(0x11A7 + index % 28);
            }
            else letters.Add(c);
        }
        return letters;
    }

    private static int Levenshtein(List<int> p, List<int> q)
    {
        var previous = new int[q.Count + 1];
        var current = new int[q.Count + 1];
        for (var j = 0; j <= q.Count; j++) previous[j] = j;
        for (var i = 1; i <= p.Count; i++)
        {
            current[0] = i;
            for (var j = 1; j <= q.Count; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (p[i - 1] == q[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[q.Count];
    }
}

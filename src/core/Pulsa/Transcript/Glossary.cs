namespace PulsaTranscript;

/// <summary>
/// The spellings a transcript should use — names, titles, team terms. A spelling list, not a source of
/// content: the refiner may only move a misheard word <i>toward</i> an entry it already sounds like.
/// </summary>
public sealed record Glossary(IReadOnlyList<string> Terms)
{
    public static Glossary Empty { get; } = new([]);

    /// <summary>
    /// Reads the list items of a markdown document (<c>- term</c> / <c>* term</c>). A note after a dash
    /// (<c>- 김민수 — 팀장</c>, <c>- 이서연 - 대리</c>) is dropped; headings and plain lines are ignored.
    /// A document with no list item at all is taken as one term per line — what a person types into a new text file.
    /// </summary>
    public static Glossary FromMarkdown(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lines = markdown.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
        var listed = lines.Any(IsListItem);
        var terms = new List<string>();
        foreach (var line in lines)
        {
            if (listed ? !IsListItem(line) : line.StartsWith('#')) continue;
            var item = listed ? line[2..] : line;
            foreach (var separator in new[] { " — ", " – ", " - " })
            {
                var at = item.IndexOf(separator, StringComparison.Ordinal);
                if (at > 0) { item = item[..at]; break; }
            }
            item = item.Trim();
            if (item.Length > 0) terms.Add(item);
        }
        return new Glossary(terms);
    }

    private static bool IsListItem(string line) =>
        line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal);
}

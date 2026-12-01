using System.Globalization;
using System.Text;

namespace Thermi.Core.Privacy;

/// <summary>
/// A line as its reader sees it, with URL's <c>%XX</c>, UTF-8 included, and JSON's <c>\uXXXX</c> undone, and where each of its
/// characters was written: an escape ending in a hex digit, as <c>%7B</c> before a sensor id's GUID, or one standing for a
/// separator, as <c>%3A</c> in a MAC or <c>%5C</c> in a user's folder, hides no value from a search, and what the search finds
/// is replaced where it was written. A quote or a backslash JSON escaped stays escaped, as undoing it would end a string early.
/// </summary>
internal sealed class EscapedText
{
    // Where each character of the text was written: the first character of its escape and the one past its last. Null for a
    // line with nothing to undo, which is the text as written.
    private readonly List<int>? _from;
    private readonly List<int>? _to;

    private EscapedText(string text, List<int>? from, List<int>? to)
    {
        Text = text;
        _from = from;
        _to = to;
    }

    /// <summary>The line with its escapes undone.</summary>
    public string Text { get; }

    /// <summary>The line <paramref name="written"/> as its reader sees it.</summary>
    public static EscapedText Of(string written)
    {
        if (written.AsSpan().IndexOfAny('%', '\\') < 0)
        {
            return new EscapedText(written, null, null);
        }

        var read = new Read(new StringBuilder(written.Length), new List<int>(written.Length), new List<int>(written.Length));
        for (var at = 0; at < written.Length;)
        {
            at = written[at] switch
            {
                '%' when Hex(written, at + 1, 2) is not null => Url(written, at, read),
                '\\' => Json(written, at, read),
                _ => read.Add(written[at], at, at + 1),
            };
        }

        return new EscapedText(read.Text.ToString(), read.From, read.To);
    }

    /// <summary>Where the <paramref name="length"/> characters of the text from <paramref name="at"/> were written.</summary>
    public (int Start, int Length) Written(int at, int length) =>
        _from is null || _to is null || length == 0 ? (at, length) : (_from[at], _to[at + length - 1] - _from[at]);

    // A run of %XX, read as UTF-8 a byte at a time; a sequence the run leaves unfinished stays as written.
    private static int Url(string written, int at, Read read)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        Span<char> chars = stackalloc char[2];
        var start = at;
        while (at < written.Length && written[at] == '%' && Hex(written, at + 1, 2) is { } value)
        {
            var count = decoder.GetChars([(byte)value], chars, flush: false);
            at += 3;
            foreach (var each in chars[..count])
            {
                read.Add(each, start, at);
            }

            start = count > 0 ? at : start;
        }

        for (; start < at; start++)
        {
            read.Add(written[start], start, start + 1);
        }

        return at;
    }

    // A backslash JSON escaped is two characters as written, and a \u escape of anything but a quote or a backslash is one.
    private static int Json(string written, int at, Read read)
    {
        if (at + 1 < written.Length && written[at + 1] == '\\')
        {
            read.Add('\\', at, at + 1);
            return read.Add('\\', at + 1, at + 2);
        }

        return at + 1 < written.Length && written[at + 1] == 'u' && Hex(written, at + 2, 4) is { } value and not 0x22 and not 0x5C
            ? read.Add((char)value, at, at + 6)
            : read.Add('\\', at, at + 1);
    }

    private static int? Hex(string written, int at, int digits) =>
        at + digits <= written.Length
        && int.TryParse(written.AsSpan(at, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private sealed record Read(StringBuilder Text, List<int> From, List<int> To)
    {
        // Adds a character written from start to end, and gives where the next one starts.
        public int Add(char each, int start, int end)
        {
            Text.Append(each);
            From.Add(start);
            To.Add(end);
            return end;
        }
    }
}

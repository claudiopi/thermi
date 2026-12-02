using System.Globalization;
using System.Text;

namespace Thermi.Core.Privacy;

/// <summary>
/// A line as its reader may see it, with URL's <c>%XX</c>, UTF-8 included, JSON's <c>\uXXXX</c> and JSON's escaped quote
/// undone, layer after layer, and where each of its characters was written: an escape ending in a hex digit, as <c>%7B</c>
/// before a sensor id's GUID, one standing for a separator, as <c>%3A</c> in a MAC, one escaped again, as <c>%257B</c>, and
/// JSON written in a JSON string would each hide a value from a search of the line as written, and what a search of a layer
/// finds is replaced where it was written. A plain text's backslash may start no escape, as one before a user's folder named
/// <c>u0123456</c>, so the line is searched as written too. A quote an escape stands for stays as written, as it would end a
/// JSON string early, and so does JSON's escaped backslash, which would escape the quote after it; URL's reads as a slash,
/// which a path's every form takes. So JSON in a JSON string is read one level deep: a quote within its values, or JSON
/// nested in it again, keeps the backslashes that stay.
/// </summary>
internal sealed class EscapedText
{
    // Where each character of the text was written: the first character of its escape and the one past its last. Null for a
    // line with nothing to undo, which is the text as written.
    private readonly List<(int From, int To)>? _written;

    // The layers undone at most: a URL's id in JSON in a JSON string, escaped once more by a log, is three; more is only a
    // text made to stall the search.
    private const int Depth = 4;

    private EscapedText(string text, List<(int From, int To)>? written)
    {
        Text = text;
        _written = written;
    }

    /// <summary>The line with its escapes undone.</summary>
    public string Text { get; }

    /// <summary>
    /// The line <paramref name="written"/> as written, then with one more layer of escapes undone each time, until nothing is
    /// left to undo or after <see cref="Depth"/> layers.
    /// </summary>
    public static IEnumerable<EscapedText> Levels(string written)
    {
        var level = new EscapedText(written, null);
        yield return level;
        for (var depth = 0; depth < Depth && level.Undone() is { } next; depth++)
        {
            yield return level = next;
        }
    }

    /// <summary>Where the <paramref name="length"/> characters of the text from <paramref name="at"/>, one at least, were written.</summary>
    public (int Start, int Length) Written(int at, int length) =>
        _written is null ? (at, length) : (_written[at].From, _written[at + length - 1].To - _written[at].From);

    // This text with one more layer of escapes undone, each character where the line wrote it; null where none changes it.
    private EscapedText? Undone()
    {
        if (Text.AsSpan().IndexOfAny('%', '\\') < 0)
        {
            return null;
        }

        var read = new Read(new StringBuilder(Text.Length), new List<(int From, int To)>(Text.Length));
        for (var at = 0; at < Text.Length;)
        {
            at = Text[at] switch
            {
                '%' when Byte(Text, at) is not null => Url(Text, at, read),
                '\\' => Json(Text, at, read),
                _ => read.Add(Text[at], at, at + 1),
            };
        }

        var undone = read.Text.ToString();
        return undone == Text
            ? null
            : new EscapedText(undone, [.. read.Written.Select(Line)]);
    }

    // Where the line wrote the characters this text holds from one place to another.
    private (int From, int To) Line((int From, int To) here)
    {
        var (start, length) = Written(here.From, here.To - here.From);
        return (start, start + length);
    }

    // A run of %XX, read as UTF-8 a byte at a time; a sequence the run leaves unfinished stays as written.
    private static int Url(string written, int at, Read read)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        Span<char> chars = stackalloc char[2];
        var start = at;
        while (Byte(written, at) is { } value)
        {
            var count = value == '\\' ? Slash(chars) : decoder.GetChars([(byte)value], chars, flush: false);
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

    private static int Slash(Span<char> chars)
    {
        chars[0] = '/';
        return 1;
    }

    // A backslash JSON escaped is two characters as written, a quote JSON escaped is one, and so is a \u escape of anything but
    // a quote or a backslash.
    private static int Json(string written, int at, Read read)
    {
        if (at + 1 < written.Length && written[at + 1] == '\\')
        {
            read.Add('\\', at, at + 1);
            return read.Add('\\', at + 1, at + 2);
        }

        if (at + 1 < written.Length && written[at + 1] == '"')
        {
            return read.Add('"', at, at + 2);
        }

        return at + 1 < written.Length && written[at + 1] == 'u' && Hex(written, at + 2, 4) is { } value and not 0x22 and not 0x5C
            ? read.Add((char)value, at, at + 6)
            : read.Add('\\', at, at + 1);
    }

    // The byte a %XX at the place stands for, but a quote's.
    private static int? Byte(string written, int at) =>
        at < written.Length && written[at] == '%' && Hex(written, at + 1, 2) is { } value and not 0x22 ? value : null;

    private static int? Hex(string written, int at, int digits) =>
        at + digits <= written.Length
        && int.TryParse(written.AsSpan(at, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private sealed record Read(StringBuilder Text, List<(int From, int To)> Written)
    {
        // Adds a character written from start to end, and gives where the next one starts.
        public int Add(char each, int start, int end)
        {
            Text.Append(each);
            Written.Add((start, end));
            return end;
        }
    }
}

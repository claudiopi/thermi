using System.Globalization;
using System.Text;

namespace Thermi.Core.Privacy;

/// <summary>
/// A line as its reader may see it, with URL's <c>%XX</c>, UTF-8 included, and JSON's <c>\uXXXX</c> undone, and where each of
/// its characters was written: an escape ending in a hex digit, as <c>%7B</c> before a sensor id's GUID, or one standing for a
/// separator, as <c>%3A</c> in a MAC, would hide a value from a search of the line as written, and what a search of this text
/// finds is replaced where it was written. A plain text's backslash may start no escape, as one before a user's folder named
/// <c>u0123456</c>, so the line is searched as written too. A quote stays as written, escaped either way, as undoing it would end a JSON string
/// early, and so does JSON's escaped backslash; URL's reads as a slash, which a path's every form takes.
/// </summary>
internal sealed class EscapedText
{
    // Where each character of the text was written: the first character of its escape and the one past its last. Null for a
    // line with nothing to undo, which is the text as written.
    private readonly List<(int From, int To)>? _written;

    private EscapedText(string text, List<(int From, int To)>? written)
    {
        Text = text;
        _written = written;
    }

    /// <summary>The line with its escapes undone.</summary>
    public string Text { get; }

    /// <summary>Whether the line has nothing to undo, so its text is the line as written.</summary>
    public bool Plain => _written is null;

    /// <summary>The line <paramref name="written"/> as written, with nothing undone.</summary>
    public static EscapedText AsWritten(string written) => new(written, null);

    /// <summary>The line <paramref name="written"/> as its reader may see it.</summary>
    public static EscapedText Of(string written)
    {
        if (written.AsSpan().IndexOfAny('%', '\\') < 0)
        {
            return new EscapedText(written, null);
        }

        var read = new Read(new StringBuilder(written.Length), new List<(int From, int To)>(written.Length));
        for (var at = 0; at < written.Length;)
        {
            at = written[at] switch
            {
                '%' when Byte(written, at) is not null => Url(written, at, read),
                '\\' => Json(written, at, read),
                _ => read.Add(written[at], at, at + 1),
            };
        }

        return new EscapedText(read.Text.ToString(), read.Written);
    }

    /// <summary>Where the <paramref name="length"/> characters of the text from <paramref name="at"/>, one at least, were written.</summary>
    public (int Start, int Length) Written(int at, int length) =>
        _written is null ? (at, length) : (_written[at].From, _written[at + length - 1].To - _written[at].From);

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

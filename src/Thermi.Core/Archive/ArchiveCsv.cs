using System.Globalization;
using System.Text;
using Thermi.Core.Agents;

namespace Thermi.Core.Archive;

/// <summary>
/// Periods of the archive as CSV, a row per series and period, as <c>thermi-cli history --csv</c> and the window's Export…
/// write it: the period's start in UTC, the id, the unit, the lowest, the average, the highest and the readings, numbers as
/// the invariant culture writes them. A spreadsheet runs a cell that starts with <c>=</c>, <c>+</c>, <c>-</c> or <c>@</c> as
/// a formula, so such a text is written behind a <c>'</c>.
/// </summary>
public static class ArchiveCsv
{
    public const string Header = "start,id,unit,min,average,max,readings";

    /// <summary>
    /// The file of <paramref name="spans"/>' CSV, and how many rows it holds besides its header: UTF-8 behind its byte order
    /// mark, without which Excel reads the units' symbols, as °C, in the PC's own code page.
    /// </summary>
    public static (byte[] Bytes, int Rows) Of(IEnumerable<SeriesSpan> spans)
    {
        var (text, rows) = TextOf(spans);
        return ([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)], rows);
    }

    private static (string Text, int Rows) TextOf(IEnumerable<SeriesSpan> spans)
    {
        var text = new StringBuilder().Append(Header).Append('\n');
        var rows = 0;
        foreach (var span in spans)
        {
            var unit = AgentReads.UnitOf(span.Series.Kind);
            foreach (var period in span.Periods)
            {
                text.Append(period.Start.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append(',')
                    .Append(Cell(span.Series.Id)).Append(',')
                    .Append(Cell(unit)).Append(',')
                    .Append(Number(period.Summary.Min)).Append(',')
                    .Append(Number(period.Summary.Average)).Append(',')
                    .Append(Number(period.Summary.Max)).Append(',')
                    .Append(period.Summary.Readings.ToString(CultureInfo.InvariantCulture)).Append('\n');
                rows++;
            }
        }

        return (text.ToString(), rows);
    }

    private static string Number(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);

    private static string Cell(string text)
    {
        var safe = text.Length > 0 && text[0] is '=' or '+' or '-' or '@' ? $"'{text}" : text;
        return safe.AsSpan().IndexOfAny(",\"\n\r") >= 0 ? $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : safe;
    }
}

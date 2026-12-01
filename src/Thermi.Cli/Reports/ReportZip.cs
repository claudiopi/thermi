using System.IO.Compression;
using System.Text;
using Thermi.Core.Agents;
using Thermi.Core.Privacy;

namespace Thermi.Cli.Reports;

/// <summary>
/// A report's zip as it is written: each text through <paramref name="names"/>' placeholders, unless the person kept the
/// names, and within <see cref="Budget"/>, past which a text is left out for its caller to name; a dump goes in whole and
/// as it is, past the budget too.
/// </summary>
internal sealed class ReportZip(Stream file, PersonalData? names, DateTimeOffset at) : IAsyncDisposable
{
    /// <summary>The most a report's texts take, in all, which keeps a report without dumps under it.</summary>
    public const long Budget = 20L * 1024 * 1024;

    // What the zip's own headers and directory take beside the texts, and what deflate adds to one it cannot shrink.
    private const long Headers = 256 * 1024;

    private readonly ZipArchive _zip = new(file, ZipArchiveMode.Create, leaveOpen: true);
    private long _held;

    /// <summary>Each file the zip holds, by its name in it.</summary>
    public List<string> Holds { get; } = [];

    /// <summary>Each part the report could not take or left out, where it was and why.</summary>
    public List<ReportGap> Missing { get; } = [];

    /// <summary>Adds <paramref name="text"/> as <paramref name="name"/>; false, adding nothing, where it would pass the budget.</summary>
    public async Task<bool> AddAsync(string name, string text, CancellationToken stop)
    {
        var bytes = Encoding.UTF8.GetBytes(names?.Scrub(text) ?? text);
        if (_held + bytes.Length > Budget - Headers)
        {
            return false;
        }

        _held += bytes.Length;
        await using (var entry = await Entry(name, CompressionLevel.Optimal).OpenAsync(stop))
        {
            await entry.WriteAsync(bytes, stop);
        }

        Holds.Add(Named(name));
        return true;
    }

    /// <summary>Adds the file at <paramref name="path"/> whole and as it is: a dump holds memory, which no placeholder reaches.</summary>
    public async Task AddFileAsync(string name, string path, CancellationToken stop)
    {
        await using (var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        await using (var to = await Entry(name, CompressionLevel.Fastest).OpenAsync(stop))
        {
            await from.CopyToAsync(to, stop);
        }

        Holds.Add(Named(name));
    }

    public ValueTask DisposeAsync() => _zip.DisposeAsync();

    // A file's name in the zip is a text the person shares too, as a log's or a crash file's may name them.
    private string Named(string name) => names?.Scrub(name) ?? name;

    private ZipArchiveEntry Entry(string name, CompressionLevel level)
    {
        var entry = _zip.CreateEntry(Named(name), level);
        entry.LastWriteTime = at;
        return entry;
    }
}

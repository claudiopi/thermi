using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Thermi.App.SettingsFile;
using Thermi.Core.Agents;
using Thermi.Core.Privacy;

namespace Thermi.Cli.Reports;

/// <summary>
/// A report's zip as it is written: each text through <paramref name="names"/>' placeholders, unless the person kept the
/// names, and within <see cref="Budget"/> of the zip's own size, past which a text is left out and named; a dump goes in
/// whole and as it is, past the budget too.
/// </summary>
internal sealed class ReportZip(Stream file, PersonalData? names, DateTimeOffset at) : IAsyncDisposable
{
    /// <summary>The most a report's zip takes without its dumps.</summary>
    public const long Budget = 20L * 1024 * 1024;

    public const string PastBudget = "The report's 20 MB were full: newer logs went first.";

    public const string Untimely = "Its names took too long to find, so it was left out rather than shared with them.";

    // What the zip's directory, written last, and the report's own summary take.
    private const long Headers = 256 * 1024;

    private readonly ZipArchive _zip = new(file, ZipArchiveMode.Create, leaveOpen: true);

    /// <summary>Each file the zip holds, by its name in it.</summary>
    public List<string> Holds { get; } = [];

    /// <summary>Each part the report could not take or left out, where it was and why.</summary>
    public List<ReportGap> Missing { get; } = [];

    /// <summary>
    /// Adds <paramref name="text"/> as <paramref name="name"/>; or adds nothing, and says why: it would pass the budget,
    /// which is weighed before its names are looked for too, or they took too long to find.
    /// </summary>
    public async Task<string?> AddAsync(string name, string text, CancellationToken stop)
    {
        var raw = Encoding.UTF8.GetBytes(text);
        if (!Fits(raw))
        {
            return PastBudget;
        }

        if (Scrubbed(text) is not { } scrubbed)
        {
            return Untimely;
        }

        var bytes = ReferenceEquals(scrubbed, text) ? raw : Encoding.UTF8.GetBytes(scrubbed);
        if (!ReferenceEquals(bytes, raw) && !Fits(bytes))
        {
            return PastBudget;
        }

        await WriteAsync(name, bytes, stop);
        return null;
    }

    /// <summary>
    /// Adds <paramref name="text"/>, the report's own summary, through the placeholders too but outside the budget, which its
    /// directory's margin holds; or adds nothing, and says why, where its names took too long to find.
    /// </summary>
    public async Task<string?> AddSummaryAsync(string name, string text, CancellationToken stop)
    {
        if (Scrubbed(text) is not { } scrubbed)
        {
            return Untimely;
        }

        await WriteAsync(name, Encoding.UTF8.GetBytes(scrubbed), stop);
        return null;
    }

    /// <summary>Adds the file at <paramref name="path"/> whole and as it is: a dump holds memory, which no placeholder reaches.</summary>
    public async Task AddFileAsync(string name, string path, CancellationToken stop)
    {
        await using (var from = ConfigStore.OpenShared(path))
        await using (var to = await Entry(name, CompressionLevel.Fastest).OpenAsync(stop))
        {
            await from.CopyToAsync(to, stop);
        }

        Holds.Add(Named(name));
    }

    public ValueTask DisposeAsync() => _zip.DisposeAsync();

    private async Task WriteAsync(string name, byte[] bytes, CancellationToken stop)
    {
        await using (var entry = await Entry(name, CompressionLevel.Optimal).OpenAsync(stop))
        {
            await entry.WriteAsync(bytes, stop);
        }

        Holds.Add(Named(name));
    }

    // The text with its names replaced, or null where they took too long to find.
    private string? Scrubbed(string text)
    {
        try
        {
            return names?.Scrub(text) ?? text;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    // Whether the bytes fit what the zip has left: as they are, or deflated as the zip will deflate them.
    private bool Fits(byte[] bytes)
    {
        var room = Budget - Headers - file.Length;
        if (bytes.Length <= room)
        {
            return true;
        }

        using var deflated = new MemoryStream();
        using (var deflate = new DeflateStream(deflated, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(bytes);
        }

        return deflated.Length <= room;
    }

    // A file's name in the zip is a text the person shares too, as a log's or a crash file's may name them.
    private string Named(string name) => names?.Scrub(name) ?? name;

    private ZipArchiveEntry Entry(string name, CompressionLevel level)
    {
        var entry = _zip.CreateEntry(Named(name), level);
        entry.LastWriteTime = at;
        return entry;
    }
}

using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.Core.Install;
using Thermi.Core.Releases;
using Thermi.Core.Updates;

namespace Thermi.App.Releases;

/// <summary>
/// What an ask of GitHub needs: the latest release's address, the handler each ask's client runs over and lets go of, the
/// file the asks are kept in, the running version, and whether the PC asks now, which the person may change meanwhile.
/// </summary>
internal sealed record ReleaseAsk(Uri Latest, Func<HttpMessageHandler> Handler, string File, string Running, Func<bool> Asks)
{
    /// <summary>Whether this build tells releases: only the workflows that build a release name it.</summary>
    public static bool Tells { get; } =
        UpdateCheck.Metadata(typeof(ReleaseAsk).Assembly).TryGetValue(ReleaseNotice.Metadata, out var tells) && tells == "true";

    public static string Version { get; } = BuildVersion.Of(typeof(ReleaseAsk).Assembly);

    /// <summary>The person's own file: <c>%LOCALAPPDATA%\thermi</c>, <c>~/.local/state/thermi</c> or a Mac's Application Support.</summary>
    public static string FileOf() => Path.Combine(OperatingSystem.IsLinux() ? UserFolders.State : UserFolders.Local, "thermi", "release.json");

    /// <summary>The real ask, over a handler made for it alone, so nothing of it stays between asks a day apart.</summary>
    public static ReleaseAsk Of(Func<bool> asks) => new(ReleaseNotice.Latest, OwnHandler, FileOf(), Version, asks);

    // A redirect is not followed: the ask reaches the one address, or tells nothing.
    private static SocketsHttpHandler OwnHandler() =>
        new() { UseCookies = false, AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.Zero };

    /// <summary>Whether this build names an update channel, which on a Mac brings a version itself.</summary>
    public static bool MacChannel => UpdateCheck.From(UpdateCheck.Metadata(typeof(ReleaseAsk).Assembly)) is not null;

    /// <summary>A Mac's choice, read before each ask, from the service's state the window writes it in.</summary>
    public static bool MacTurnedOff()
    {
        var state = Path.Combine(UserFolders.Local, "thermi", "update", UpdateState.FileName);
        try
        {
            return ReleaseNotice.MacTurnedOff(System.IO.File.Exists(state) ? System.IO.File.ReadAllText(state) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The version About tells of, read from the file the overlay keeps, on a PC with <paramref name="channel"/> or none.</summary>
    public static ReleaseVersion? Newer(bool channel, bool turnedOff) =>
        ReleaseNotice.Asks(Tells, channel, turnedOff) ? ReleaseNotice.Newer(asks: true, ReleaseFile.Read(FileOf()) ?? new(), Version) : null;
}

/// <summary>The file of the asks: none is no ask, and one that cannot be read now, as another overlay moves it in, is null.</summary>
internal static class ReleaseFile
{
    public static ReleaseNews? Read(string path)
    {
        try
        {
            return ReleaseNews.Read(File.Exists(path) ? File.ReadAllText(path) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// The overlay's asks of GitHub for the latest release, at most once a day
/// (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md): made only where the PC asks, which its host decides.
/// </summary>
internal sealed partial class ReleaseWatch(ReleaseAsk ask, TimeProvider time, ILogger log)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static volatile ReleaseWatch? _shown;

    private readonly DateTimeOffset _started = time.GetUtcNow();
    private volatile ReleaseNews _news = ReleaseFile.Read(ask.File) ?? new();

    /// <summary>The release above the running version that the last ask found, or null.</summary>
    public ReleaseVersion? Newer => ReleaseNotice.Newer(ask.Asks(), _news, ask.Running);

    /// <summary>What this process's menus tell of: its started watch's newer release, or none where it asks nothing.</summary>
    public static ReleaseVersion? Shown => _shown?.Newer;

    /// <summary>
    /// Starts this process's watch, asking until <paramref name="stop"/>, where the build tells releases and the PC has no
    /// <paramref name="channel"/>; <paramref name="turnedOff"/> is read before each ask, so a choice changed meanwhile holds.
    /// </summary>
    public static void Start(bool channel, Func<bool> turnedOff, TimeProvider time, ILoggerFactory logs, CancellationToken stop)
    {
        if (!ReleaseAsk.Tells || channel)
        {
            return;
        }

        var watch = new ReleaseWatch(ReleaseAsk.Of(() => !turnedOff()), time, logs.CreateLogger<ReleaseWatch>());
        _shown = watch;
        _ = watch.RunAsync(stop);
    }

    /// <summary>Asks whenever due, until <paramref name="stop"/>; whatever an ask meets ends nothing.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(NextWait(), time, stop);
                await AskIfDueAsync(stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The overlay stops, which is how the asks end.
        }
    }

    /// <summary>
    /// How long the loop waits before it looks again: until the next ask, or a day while asks are off, so a choice turned off
    /// costs nothing and one turned back on is heard within a day.
    /// </summary>
    public TimeSpan NextWait()
    {
        if (!ask.Asks())
        {
            return ReleaseNotice.Every;
        }

        var now = time.GetUtcNow();
        var wait = ReleaseNotice.Next(asks: true, _started, _news.LastAsk, now)!.Value - now;
        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }

    /// <summary>
    /// Asks once if an ask is due now, and keeps when it asked and what it found in the file, read again first, as another
    /// overlay of the person's may have asked meanwhile.
    /// </summary>
    public async Task AskIfDueAsync(CancellationToken stop)
    {
        var now = time.GetUtcNow();
        _news = ReleaseFile.Read(ask.File) ?? _news;
        if (!ask.Asks() || ReleaseNotice.Next(asks: true, _started, _news.LastAsk, now) > now)
        {
            return;
        }

        var found = await AskAsync(stop);
        _news = new ReleaseNews(now, found ?? _news.Latest);
        await KeepAsync(stop);
    }

    // Written aside, under a name of this write's own, and moved in whole, so another overlay never reads half of it.
    private async Task KeepAsync(CancellationToken stop)
    {
        var aside = $"{ask.File}.{Guid.NewGuid():N}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ask.File)!);
            await File.WriteAllTextAsync(aside, _news.Write(), stop);
            File.Move(aside, ask.File, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NotKept(log, ask.File, ex);
            try
            {
                File.Delete(aside);
            }
            catch (Exception left) when (left is IOException or UnauthorizedAccessException)
            {
                NotKept(log, aside, left);
            }
        }
    }

    private async Task<ReleaseVersion?> AskAsync(CancellationToken stop)
    {
        using var within = new CancellationTokenSource(Wait, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, within.Token);
        using var client = new HttpClient(ask.Handler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Get, ask.Latest);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("thermi", null));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, both.Token);
            var found = ReleaseNotice.Read((int)response.StatusCode, await BodyAsync(response.Content, both.Token));
            Asked(log, (int)response.StatusCode, found);
            return found;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !stop.IsCancellationRequested))
        {
            NotAsked(log, ex);
            return null;
        }
    }

    // At most one byte past the longest answer read, which then tells nothing, so a server that never ends costs nothing.
    private static async Task<byte[]> BodyAsync(HttpContent content, CancellationToken stop)
    {
        await using var stream = await content.ReadAsStreamAsync(stop);
        using var read = new MemoryStream();
        var buffer = new byte[81920];
        int got;
        while (read.Length <= ReleaseNotice.Longest && (got = await stream.ReadAsync(buffer, stop)) > 0)
        {
            await read.WriteAsync(buffer.AsMemory(0, got), stop);
        }

        return read.ToArray();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Asked GitHub for thermi's latest release: {Status}, found {Found}")]
    private static partial void Asked(ILogger logger, int status, ReleaseVersion? found);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not ask GitHub for thermi's latest release")]
    private static partial void NotAsked(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not keep the last ask of GitHub in {Path}")]
    private static partial void NotKept(ILogger logger, string path, Exception error);
}

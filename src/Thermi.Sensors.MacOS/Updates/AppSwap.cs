using System.Security.Cryptography;
using Thermi.Core.Updates;
using Thermi.Sensors.MacOS.Native;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// Replaces the person's <c>thermi.app</c> whole or not at all (docs/adr/0036-mac-updates-that-go-back.md): a new app is unpacked
/// beside it, on its volume, checked there, and swapped with it in one rename, so at every moment, a power cut's too,
/// the path holds one whole app. The one it replaced is kept in the person's Application Support, to go back to.
/// </summary>
internal sealed class AppSwap(string app, UpdateFolder folder, string? team, TimeProvider time)
{
    private const string StagePrefix = ".thermi-update-";

    private const UnixFileMode PersonOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // A program answers --version before it reads or opens anything, at once even on a cold disk.
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(30);

    // The programs launchd and the person start without AppKit, each of which answers with its version.
    private static readonly string[] Answering = ["thermi-sensors", "thermi-cli"];

    private string Parent => Path.GetDirectoryName(app)!;

    /// <summary>
    /// Why the person cannot replace the app, or null when they can: only its owner updates it, so two accounts that may
    /// both write Applications never swap it at once, nor delete each other's stage.
    /// </summary>
    public string? Blocked() =>
        SystemLibrary.Writable(app) && SystemLibrary.Writable(Parent) && Owned(app)
            ? null
            : $"{app} is not the person's to replace, as when another account installed it";

    /// <summary>
    /// Whether the app in place is still <paramref name="self"/>: once another process swapped in a new one, this one
    /// runs from the bundle swapped away, and makes way rather than check. Only a service in place that answers another
    /// version tells so; one that answers nothing leaves this one checking, or it would make way at every check.
    /// </summary>
    public async Task<bool> IsAsync(ReleaseVersion self, CancellationToken stop)
    {
        var ran = await Programs.RunAsync(Path.Combine(app, "Contents", "MacOS", Answering[0]), ["--version"], Answer, time, stop);
        return ran.Exit != 0 || ran.Out == self.ToString();
    }

    /// <summary>A new folder beside the app for one to unpack into, once those an earlier check left when it was cut are gone.</summary>
    public string Stage()
    {
        foreach (var left in Directory.EnumerateDirectories(Parent, StagePrefix + "*"))
        {
            UpdateFolder.Delete(left);
        }

        var stage = Path.Combine(Parent, StagePrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)));
        Directory.CreateDirectory(stage, PersonOnly);
        return stage;
    }

    /// <summary>
    /// Why the app unpacked in <paramref name="stage"/> may not be taken as <paramref name="version"/>, or null when its
    /// signature is thermi's, its programs answer as that version and its service serves.
    /// </summary>
    public async Task<Refusal?> CheckAsync(string stage, ReleaseVersion version, CancellationToken stop)
    {
        var next = Path.Combine(stage, AppUnpacker.App);
        return await TrustAsync(next, version, stop) ?? await ServiceProbe.RefusalAsync(next, folder.Probe, variables: null, time, stop);
    }

    /// <summary>
    /// Swaps the app checked in <paramref name="stage"/> in, and back out when its programs do not answer as
    /// <paramref name="version"/> in place: why it was refused, or null, whether it is in place, and whether the one
    /// before was kept to go back to.
    /// </summary>
    public async Task<(Refusal? Refused, bool InPlace, bool Kept)> SwapAsync(string stage, ReleaseVersion version)
    {
        var next = Path.Combine(stage, AppUnpacker.App);
        try
        {
            SystemLibrary.Swap(next, app);
        }
        catch (IOException ex)
        {
            return (new Refusal(ex.Message, ForTheApp: false), false, false);
        }

        // The app before leaves the stage at once, which the next check deletes should this one be killed here, for beside
        // the app kept, which it replaces only once the new one answered: one that does not leaves the Mac as it was.
        var kept = Move(next, folder.Keeping);
        var before = kept ? folder.Keeping : next;

        // Once swapped, the check runs to its end, a stop's too, so the app in place is always one that answered there.
        if (await AnswersAsync(app, version, CancellationToken.None) is not { } failed)
        {
            return (null, true, kept && Move(folder.Keeping, folder.Previous));
        }

        try
        {
            SystemLibrary.Swap(before, app);
            UpdateFolder.Delete(before);
            return (failed with { Why = $"{failed.Why} once in place, so the app before it is back" }, false, false);
        }
        catch (IOException ex)
        {
            // Left in place on probation, which goes back to the app before it.
            kept = kept && Move(folder.Keeping, folder.Previous);
            var where = kept ? $"kept in {folder.Previous}" : "lost";
            return (failed with { Why = $"{failed.Why} once in place, and the app before it, {where}, could not come back: {ex.Message}" }, true, kept);
        }
    }

    /// <summary>Why the kept app may not go back in place as <paramref name="previous"/>, checked where it is kept, or null.</summary>
    public async Task<Refusal?> CheckKeptAsync(ReleaseVersion previous, CancellationToken stop)
    {
        // A swap cut once the new app was in place left the one before it beside the app kept before, which it replaces.
        if (Directory.Exists(folder.Keeping))
        {
            Move(folder.Keeping, folder.Previous);
        }

        return Directory.Exists(folder.Previous)
            ? await TrustAsync(folder.Previous, previous, stop)
            : new Refusal($"{folder.Previous} is gone", ForTheApp: false);
    }

    /// <summary>
    /// Swaps the kept app, checked, back in place from where it is kept, so it is never anywhere a check could delete it,
    /// and out again when it does not answer as <paramref name="previous"/> there: why it could not stay, or null.
    /// </summary>
    public async Task<Refusal?> SwapBackAsync(ReleaseVersion previous)
    {
        try
        {
            SystemLibrary.Swap(folder.Previous, app);
        }
        catch (IOException ex)
        {
            return new Refusal(ex.Message, ForTheApp: false);
        }

        if (await AnswersAsync(app, previous, CancellationToken.None) is { } failed)
        {
            try
            {
                SystemLibrary.Swap(folder.Previous, app);
                return failed with { Why = $"{failed.Why} once in place, so the app it was to replace is back" };
            }
            catch (IOException ex)
            {
                var why = $"{failed.Why} once in place, and the app it was to replace, kept in {folder.Previous}, could not come back";
                return failed with { Why = $"{why}: {ex.Message}" };
            }
        }

        UpdateFolder.Delete(folder.Previous);
        return null;
    }

    private async Task<Refusal?> TrustAsync(string candidate, ReleaseVersion version, CancellationToken stop) =>
        await AppSignature.RefusalAsync(candidate, team, time, stop) ?? await AnswersAsync(candidate, version, stop);

    // The manifest signs the zip, and the programs inside say what they are, so a manifest cannot relabel an older release.
    private async Task<Refusal?> AnswersAsync(string candidate, ReleaseVersion version, CancellationToken stop)
    {
        foreach (var program in Answering)
        {
            var ran = await Programs.RunAsync(Path.Combine(candidate, "Contents", "MacOS", program), ["--version"], Answer, time, stop);
            if (ran.Exit != 0 || ran.Out != version.ToString())
            {
                return new Refusal($"its {program} answered {ran.Exit} and \"{ran.Out}\", not {version}", ForTheApp: !ran.Unanswered);
            }
        }

        return null;
    }

    // Only a file's owner, or root, may change its mode, which this sets to what it is, changing nothing.
    private static bool Owned(string path)
    {
        try
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path));
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    // Applications and the person's Library share a volume on every Mac since APFS; anywhere else, the app before is let go.
    private static bool Move(string from, string to)
    {
        try
        {
            if (Directory.Exists(to))
            {
                Directory.Delete(to, recursive: true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(to)!, PersonOnly);
            Directory.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

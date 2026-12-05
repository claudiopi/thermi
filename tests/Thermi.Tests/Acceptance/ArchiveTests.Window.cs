using System.Globalization;
using Thermi.Core.Bridge;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Bridge;

namespace Thermi.Tests.Acceptance;

/// <summary>"Clear history…" as the window's bridge answers it, on a copy of a recorded history.</summary>
public sealed partial class ArchiveTests
{
    // The window's clear: refused raised, and of a history that is a file or a link; one the files refuse answered as an error
    // that leaves nothing beside; one while another thermi holds the lock past its second answered false, clearing nothing;
    // then one past a file held open and one a write cut short left, after which the bridge answers the size the files take.
    private static async Task WindowClearsAsync()
    {
        using var settings = new SettingsFolder();
        var local = settings.Profile["LOCALAPPDATA"];
        var history = Path.Combine(local, "history");
        await Windows.Tests.Archives.RecordedArchive.CopyTo(history, SettingsFolder.Started);
        var files = Directory.GetFiles(history).Length;
        await RefusedAsync(settings, history, raised: true);
        await File.WriteAllTextAsync(Path.Combine(local, "file"), "", TestContext.Current.CancellationToken);
        await RefusedAsync(settings, Path.Combine(local, "file"));
        if (Linked(Path.Combine(local, "link"), history))
        {
            await RefusedAsync(settings, Path.Combine(local, "link"));
        }

        Directory.CreateDirectory(Path.Combine(history, "cleared"));
        await RefusedAsync(settings, history);
        Assert.Equal(files, Directory.GetFiles(history).Length);
        Directory.Delete(Path.Combine(history, "cleared"));
        await File.WriteAllTextAsync(Path.Combine(history, "new-hours-2026-11.v1"), "a", TestContext.Current.CancellationToken);
        await using var window = await ArchiveBridge.OpenAsync(settings, new ThermiConfig(), history);
        using (new FileStream(Path.Combine(history, "history.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var kept = Directory.GetFiles(history);
            var waited = window.Bridge.ClearHistory();
            await settings.StepWhileAsync(waited);
            Assert.False(await waited);
            Assert.Equal(kept, Directory.GetFiles(history));
        }

        using (Held([Directory.GetFiles(history, "minutes-*")[0]]))
        {
            Assert.True(await window.Bridge.ClearHistory());
        }

        var size = Directory.GetFiles(history).Sum(file => new FileInfo(file).Length);
        var number = Math.Round(size / 1e6, 1).ToString("0.0", CultureInfo.CurrentCulture);
        Assert.Equal(Texts.English.Format(CultureInfo.CurrentCulture, WindowText.HistoryTakes, number), await window.Bridge.HistorySize());
        Assert.Empty(Directory.GetFiles(history, "new-*"));
    }

    private static async Task RefusedAsync(SettingsFolder settings, string history, bool raised = false)
    {
        await using var window = await ArchiveBridge.OpenAsync(settings, new ThermiConfig(), history, raised: raised);
        await Assert.ThrowsAsync<BridgeCallException>(window.Bridge.ClearHistory);
    }

    // Where the OS lets the test make one, as Linux does and Windows does an administrator or a PC in developer mode.
    private static bool Linked(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A reader holding each file, sharing reads and writes but not deletes: where the OS has deletes wait, as Windows does,
    // none goes.
    private static Holding Held(string[] files) => new([.. files.Select(file => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))]);

    private sealed class Holding(List<FileStream> files) : IDisposable
    {
        public void Dispose() => files.ForEach(file => file.Dispose());
    }
}

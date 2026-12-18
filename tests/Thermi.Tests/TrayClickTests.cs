using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Gestures;
using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.Tests;

/// <summary>Where a click on a tray icon, on a button of one of thermi's notices, or on thermi's own icon leads, on every OS.</summary>
public sealed class TrayClickTests
{
    // A plain start brings back what the person hid, and opens the window while anything shows; show brings back whatever
    // is hidden, hide hides what shows, and settings opens the window. "" is a start that leaves everything as it is.
    [Theory] // Rows: each an ask, from the icon or not, that Thermi.App's launch decides apart; Stryker mutates no Thermi.App
    [InlineData(nameof(LaunchAsk.Open), true, 1, 0, nameof(MenuEntry.ShowOverlays))]
    [InlineData(nameof(LaunchAsk.Open), false, 1, 0, nameof(MenuEntry.Settings))]
    [InlineData(nameof(LaunchAsk.Open), false, 1, 1, nameof(MenuEntry.ShowOverlay))]
    [InlineData(nameof(LaunchAsk.Open), false, 2, 2, nameof(MenuEntry.ShowHiddenOverlays))]
    [InlineData(nameof(LaunchAsk.Open), false, 2, 1, nameof(MenuEntry.Settings))]
    [InlineData(nameof(LaunchAsk.Show), true, 1, 0, nameof(MenuEntry.ShowOverlays))]
    [InlineData(nameof(LaunchAsk.Show), false, 2, 1, nameof(MenuEntry.ShowOverlay))]
    [InlineData(nameof(LaunchAsk.Show), false, 1, 0, "")]
    [InlineData(nameof(LaunchAsk.Hide), false, 2, 1, nameof(MenuEntry.HideOverlays))]
    [InlineData(nameof(LaunchAsk.Hide), true, 1, 0, "")]
    [InlineData(nameof(LaunchAsk.Hide), false, 1, 1, "")]
    [InlineData(nameof(LaunchAsk.Settings), true, 1, 0, nameof(MenuEntry.Settings))]
    public void AStartOfThermiBringsHiddenOverlaysBackOrOpensTheWindow(string ask, bool hideOverlays, int overlays, int hidden, string row)
    {
        var config = new ThermiConfig();
        for (var count = 1; count < overlays; count++)
        {
            config = OverlayEdits.Add(config).Config;
        }

        for (var at = 0; at < hidden; at++)
        {
            config = OverlayEdits.SetHidden(config, at, true).Config;
        }

        Assert.Equal(row, Launches.RowOf(Enum.Parse<LaunchAsk>(ask), config, hideOverlays)?.Entry.ToString() ?? "");
    }

    // Where no overlay runs, show and a plain start from thermi's icon start it with every overlay shown; any other plain
    // start, as the one at sign-in, keeps what the person hid.
    [Theory] // Rows: each an ask, from the icon or not, that Thermi.App's launch decides apart; Stryker mutates no Thermi.App
    [InlineData(nameof(LaunchAsk.Show), false, 0)]
    [InlineData(nameof(LaunchAsk.Open), true, 0)]
    [InlineData(nameof(LaunchAsk.Open), false, 2)]
    public void AStartWhereNoneRunsShowsEveryOverlayForShowAndTheIcon(string ask, bool fromIcon, int hidden)
    {
        var config = OverlayEdits.Add(new ThermiConfig()).Config;
        config = OverlayEdits.SetHidden(OverlayEdits.SetHidden(config, 0, true).Config, 1, true).Config;

        Assert.Equal(hidden, Launches.AtStart(Enum.Parse<LaunchAsk>(ask), fromIcon, config).Overlays.Count(overlay => overlay.Hidden));
    }
    // Each entry of thermi's icon starts thermi with its command and says the text of thermi's menu in every language: the
    // jump list takes its texts as it is written, and Linux's launcher carries each language's in its file.
    [Fact]
    public void TheIconsEntriesStartThermiAndSayTheMenusTexts()
    {
        var launcher = Groups(File.ReadAllLines(Path.Combine(TestFiles.Root, "src", "Thermi.Linux", "Packaging", "io.github.claudiopi.thermi.desktop")));
        var main = launcher["Desktop Entry"];

        Assert.Equal(($"thermi {Launches.IconOption}", string.Concat(Launches.Tasks.Select(task => task.Command + ";"))), (main["Exec"], main["Actions"]));
        Assert.All(Launches.Tasks, task =>
        {
            var action = launcher[$"Desktop Action {task.Command}"];
            Assert.Equal($"thermi {task.Command}", action["Exec"]);
            Assert.All(Texts.Languages, language =>
                Assert.Equal(Texts.Of(language).Of(task.Entry), action[language == Texts.Fallback ? "Name" : $"Name[{language}]"]));
        });
    }

    // A desktop file's groups, each its keys and their values; comments and blank lines are no keys.
    private static Dictionary<string, Dictionary<string, string>> Groups(IEnumerable<string> lines)
    {
        var groups = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var group = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines.Where(line => line.Length > 0 && line[0] != '#'))
        {
            if (line[0] == '[')
            {
                group = groups[line.Trim('[', ']')] = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            else if (line.Split('=', 2) is [var key, var value])
            {
                group[key] = value;
            }
        }

        return groups;
    }

    [Fact]
    public void AnIconOpensTheWindowOnItsItemsOverlayOrTheFirst()
    {
        var two = OverlayEdits.Add(new ThermiConfig()).Config;
        var second = two.Overlays[1].Items[2].Id;

        Assert.Equal(1, TrayScene.OverlayOf(two, second));
        Assert.Equal(0, TrayScene.OverlayOf(two, two.Overlays[0].Items[0].Id));
        Assert.Equal(0, TrayScene.OverlayOf(two, null));
        Assert.Equal(0, TrayScene.OverlayOf(two, "gone"));
    }

    // A click on thermi's icon shows the overlays it hid, or opens its menu; an item's opens its menu, and its double-click
    // the window on it; a double-click on thermi's does nothing more than its two clicks.
    [Theory] // Rows: each a press on each kind of icon, hidden or not, that Thermi.App's gestures tell apart; Stryker mutates no Thermi.App
    [InlineData(null, nameof(TrayPress.Activate), true, nameof(TrayAnswer.Paint))]
    [InlineData(null, nameof(TrayPress.Activate), false, nameof(TrayAnswer.Menu))]
    [InlineData(null, nameof(TrayPress.Menu), true, nameof(TrayAnswer.Menu))]
    [InlineData(null, nameof(TrayPress.Twice), false, nameof(TrayAnswer.None))]
    [InlineData("cpu.temperature", nameof(TrayPress.Activate), false, nameof(TrayAnswer.None))]
    [InlineData("cpu.temperature", nameof(TrayPress.Menu), false, nameof(TrayAnswer.Menu))]
    [InlineData("cpu.temperature", nameof(TrayPress.Twice), false, nameof(TrayAnswer.Settings))]
    public void APressOnAnIconDoesWhatItDoesOnWindows(string? item, string press, bool hidden, string answer)
    {
        var visibility = new OverlayVisibility { HideOverlays = hidden };

        Assert.Equal(answer, TrayPresses.Of(item, Enum.Parse<TrayPress>(press), visibility).ToString());
        Assert.Equal(hidden && answer != nameof(TrayAnswer.Paint), visibility.HideOverlays);
    }

    // Each button does what its notice is about while that notice still shows, the failed driver's fix's details opening
    // the window; one whose matter ended, as another notice took its place, does nothing.
    [Theory] // Rows: each a notice's button, showing or ended, that Thermi.App answers apart; Stryker mutates no Thermi.App
    [InlineData(NoticeKind.OverlaysHidden, NoticeButtons.ShowThem, true, "shown")]
    [InlineData(NoticeKind.OverlaysHidden, NoticeButtons.ShowIt, true, "shown")]
    [InlineData(NoticeKind.OverlayHidden, NoticeButtons.ShowIt, true, "unhidden")]
    [InlineData(NoticeKind.ClickThrough, NoticeButtons.Undo, true, "clicks")]
    [InlineData(NoticeKind.DriverFailed, NoticeButtons.Details, true, "window")]
    [InlineData(NoticeKind.OverlaysHidden, NoticeButtons.GotIt, true, "")]
    [InlineData(NoticeKind.OverlaysHidden, NoticeButtons.ShowThem, false, "")]
    [InlineData(NoticeKind.ClickThrough, NoticeButtons.Undo, false, "")]
    public async Task ANoticesButtonDoesWhatItSaysWhileItsNoticeShows(NoticeKind kind, NoticeButtons button, bool showing, string done)
    {
        var folder = Directory.CreateTempSubdirectory("thermi-notice-");
        try
        {
            var (did, changed) = await ClickAsync(Path.Combine(folder.FullName, "settings.json"), new Notice(kind, button) { Overlays = [0] }, showing);

            Assert.Equal(done, did);
            Assert.Equal(done.Length > 0, changed);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // Clicks the notice's button over one overlay hidden with click-through on, and Hide overlays set: what it undid.
    private static async Task<(string Did, bool Changed)> ClickAsync(string file, Notice notice, bool showing)
    {
        // A whole file, which a save writes over at once, never waiting on the clock for one still being written.
        await File.WriteAllTextAsync(file, ThermiConfigJson.Write(new ThermiConfig()), TestContext.Current.CancellationToken);
        var time = new FakeTimeProvider();
        var store = new ConfigStore(file, time, () => false);
        await using var settings = new Settings(store, time, NullLogger.Instance);
        settings.Edit(config => config with { Overlays = [config.Overlays[0] with { Hidden = true, ClickThrough = true }] });
        var visibility = new OverlayVisibility { HideOverlays = true };

        var opened = false;
        var changed = NoticeChoices.Choose(
            notice, notice.Buttons, showing ? notice : null, settings, visibility, (_, after) => new EditResult(after), () => opened = true);

        string[] did =
        [
            !visibility.HideOverlays ? "shown" : "",
            !settings.Config.Overlays[0].Hidden ? "unhidden" : "",
            !settings.Config.Overlays[0].ClickThrough ? "clicks" : "",
            opened ? "window" : "",
        ];
        return (string.Concat(did), changed);
    }
}

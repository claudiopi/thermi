extern alias sensors;

using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.MacOS.Tests.Desktop;
using AppSwap = sensors::Thermi.Sensors.MacOS.Updates.AppSwap;
using UpdateFolder = sensors::Thermi.Sensors.MacOS.Updates.UpdateFolder;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>What a running thermi makes of the app in place when no update swapped it: one gone, and one the person cannot write.</summary>
public sealed partial class PackageTests
{
    // Spec 008, A42: the person moved the app to the Trash, as the Finder does, so nothing is in its place to hand over to:
    // the overlay goes on through the seconds in which it would have handed over, three paints a second apart, and starts
    // nothing.
    [Fact(Timeout = Bound.Test)]
    public async Task TheOverlayStaysWhenItsAppIsGoneOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var session = mac.Session;
        var installed = await InstallAsync(session, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var overlay = OverlayConfig.First with { Position = new Position(main.X + 100, main.Y + 100) };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay] }, cancel);
        var thermi = session.Start(Path.Combine(installed, "Contents", "MacOS", "thermi"), ["--trace"]);
        await Traced.FirstAsync(thermi.Error, Traced.Shown, cancel);

        Directory.Move(installed, Path.Combine(Directory.CreateDirectory(Path.Combine(session.Home, ".Trash")).FullName, "thermi.app"));
        for (var paint = 0; paint < 3; paint++)
        {
            await TestMac.PaintedAsync(thermi, cancel);
        }

        Assert.Equal(thermi.Id, Assert.Single(await PidsAsync(session, installed, cancel)));
    }

    // Spec 008, A43: a build that updates itself, installed where the person may not write, as an administrator's install
    // leaves it: About says why it takes no update, and the service names the folder, as a standard account's Applications.
    [Fact(Timeout = Bound.Test)]
    public async Task AboutSaysWhyAnAppThePersonCannotWriteTakesNoUpdate()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(null, cancel);
        var session = mac.Session;
        var installed = await InstallAsync(session, cancel, Built.ChannelApp);
        var applications = Path.GetDirectoryName(installed)!;
        var writable = File.GetUnixFileMode(applications);
        File.SetUnixFileMode(applications, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var blocked = new AppSwap(installed, new UpdateFolder(Path.Combine(session.Home, "update")), team: null, TimeProvider.System).Blocked();
            Assert.StartsWith($"{applications} ", blocked ?? "", StringComparison.Ordinal);

            // The page is looked at as soon as the window starts, before System Events knows its process or its window, as
            // it may still not a moment after the window is key: the look waits for them.
            var window = session.Start(Path.Combine(installed, "Contents", "MacOS", "thermi"), ["settings", "--trace"]);

            // The window opens on the first item's page, and About is on the Settings page, which a person clicks in the list:
            // the window, just opened from a shell, is not yet the one keys go to, so ⌘, would reach no page. About is low in
            // the page's second column, which may be below the window's edge, so it is pressed as VoiceOver presses it.
            var (x, y) = await WindowPage.CenterAsync(session, window.Id, Texts.English.Of(UiText.SettingsPage), cancel, "AXStaticText");
            await Input.ClickAsync(session, x, y, cancel);
            var about = Texts.English.Of(WindowText.AboutThermi);
            await WindowPage.CenterAsync(session, window.Id, about, cancel);
            await WindowPage.PressAsync(session, window.Id, about, cancel, starts: true);
            var says = await WindowPage.ShowsAsync(session, window.Id, Texts.English.Of(WindowText.UpdatesCannotReplace), cancel);

            // Closed as a person closes it, so it ends through its Main.
            await Input.KeyAsync(session, Input.W, cancel, Input.Command, window.Id);
            await window.WaitForExitAsync(cancel);
            Assert.True(says, "About did not say why the app takes no update.");
        }
        finally
        {
            File.SetUnixFileMode(applications, writable);
        }
    }
}

extern alias sensors;

using Thermi.Core.Translations;
using Thermi.Core.Updates;
using Thermi.MacOS.Tests.Desktop;
using UpdateStateFile = sensors::Thermi.Sensors.MacOS.Updates.UpdateStateFile;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>General's updates switch and channel, clicked in the window of an installed app given a channel.</summary>
public sealed partial class PackageTests
{
    // Spec 017, A5 on a Mac: the switch turned off behind its dialog, then on, and Beta picked behind its own, each written
    // into the person's state as the person, with no prompt; a pick while a check holds the state's lock past its minute
    // writes nothing and says it failed, and picked again once the lock is let go, it is written.
    [Fact(Timeout = Bound.Test)]
    public async Task TheUpdatesSwitchWritesTheInstallsChoice()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(null, cancel);
        var session = mac.Session;
        var installed = await InstallAsync(session, cancel, Built.ChannelApp);
        var state = new UpdateStateFile(Path.Combine(session.Home, "Library", "Application Support", "thermi", "update"));
        var window = await OpenSettingsAsync(session, installed, cancel);
        var updates = Texts.English.Of(WindowText.AutoUpdates);
        await ClickAsync(session, window.Id, updates, "AXCheckBox", cancel);
        await ConfirmAsync(session, window.Id, Texts.English.Of(WindowText.UpdatesTurnOff), cancel);
        var off = await WrittenAsync(state, written => written.AutoUpdates == false, cancel);
        await ClickAsync(session, window.Id, updates, "AXCheckBox", cancel);
        var on = await WrittenAsync(state, written => written.AutoUpdates == true, cancel);
        await CloseAsync(session, window, cancel);

        // Opened again, the page reads the switch on, so the channel may change.
        window = await OpenSettingsAsync(session, installed, cancel);
        bool failed;
        using (state.Hold())
        {
            await PickBetaAsync(session, window.Id, cancel);
            failed = await WindowPage.ShowsAsync(session, window.Id, Texts.English.Of(WindowText.UpdatesChangeFailed), cancel);
        }

        var held = state.Read().Channel;
        await PickBetaAsync(session, window.Id, cancel);
        var beta = await WrittenAsync(state, written => written.Channel == Manifest.Beta, cancel);
        await CloseAsync(session, window, cancel);
        Assert.Equal((false, true, true, null), (off.AutoUpdates, on.AutoUpdates, failed, held));
        Assert.Equal((true, Manifest.Beta), (beta.AutoUpdates, beta.Channel));
    }

    // The window of the installed app on the Settings page, which a person opens with its gear.
    private static async Task<SessionProcess> OpenSettingsAsync(OwnSession session, string installed, CancellationToken cancel)
    {
        var window = session.Start(Path.Combine(installed, "Contents", "MacOS", "thermi"), ["settings", "--trace"]);
        var (x, y) = await WindowPage.CenterAsync(session, window.Id, Texts.English.Of(UiText.SettingsPage), cancel);
        await Input.ClickAsync(session, x, y, cancel);
        return window;
    }

    // Closed as a person closes it, so it ends through its Main.
    private static async Task CloseAsync(OwnSession session, SessionProcess window, CancellationToken cancel)
    {
        await Input.KeyAsync(session, Input.W, cancel, Input.Command, window.Id);
        await window.WaitForExitAsync(cancel);
    }

    // A person's click on the segment's word, which is what they see of the radio: a click there that opens no dialog fails
    // saying where the word and the radio's own box are, rather than waiting on a dialog that never comes.
    private static async Task PickBetaAsync(OwnSession session, int window, CancellationToken cancel)
    {
        var beta = Texts.English.Of(WindowText.ChannelBeta);
        var radio = await WindowPage.CenterAsync(session, window, beta, cancel, "AXRadioButton");
        var word = await WindowPage.CenterAsync(session, window, beta, cancel, "AXStaticText");
        await Input.ClickAsync(session, word.X, word.Y, cancel);
        var asked = await WindowPage.ShowsAsync(session, window, Texts.English.Of(WindowText.BetaTitle), cancel);
        Assert.True(asked, $"A click on Beta's word at {word} opened no dialog; the radio's box is centered at {radio}.");
        await WindowPage.PressAsync(session, window, Texts.English.Of(WindowText.UseBeta), cancel);
    }

    // A dialog's button, pressed once the page draws the dialog, a moment after the click that opens it.
    private static async Task ConfirmAsync(OwnSession session, int window, string name, CancellationToken cancel)
    {
        await WindowPage.CenterAsync(session, window, name, cancel);
        await WindowPage.PressAsync(session, window, name, cancel);
    }

    // A person's click on the switch, which is drawn where its control is.
    private static async Task ClickAsync(OwnSession session, int window, string name, string role, CancellationToken cancel)
    {
        var (x, y) = await WindowPage.CenterAsync(session, window, name, cancel, role);
        await Input.ClickAsync(session, x, y, cancel);
    }

    // The state as the window wrote it, looked at every tenth of a second until it says what is asked, within a line's bound.
    private static async Task<UpdateState> WrittenAsync(UpdateStateFile state, Func<UpdateState, bool> asked, CancellationToken cancel)
    {
        var end = TimeProvider.System.GetUtcNow() + Bound.Line;
        var read = state.ReadOrNone();
        while (!asked(read) && TimeProvider.System.GetUtcNow() < end)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, cancel);
            read = state.ReadOrNone();
        }

        return read;
    }
}

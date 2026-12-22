namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The Mac's light or dark appearance, switched as System Settings switches it: through the window server, which writes
/// <c>AppleInterfaceStyle</c> and tells every app. Written to the preferences alone, it reaches no app's AppKit.
/// </summary>
internal static class Appearance
{
    // SkyLight's own switch, which System Settings calls: dark, light, or as AppleInterfaceStyle says now, to put it back.
    // It answers nothing, even where the window server never got it, so the script asks the server what it shows then: a
    // switch that did not take fails here, by its name, and not later as a picture of thermi in the wrong look.
    private const string Switch = """
        ObjC.import('Foundation');
        function run(argv) {
          $.NSBundle.bundleWithPath('/System/Library/PrivateFrameworks/SkyLight.framework').load;
          ObjC.bindFunction('SLSSetAppearanceThemeLegacy', ['void', ['bool']]);
          ObjC.bindFunction('SLSGetAppearanceThemeLegacy', ['bool', []]);
          ObjC.bindFunction('SLSMainConnectionID', ['int', []]);
          const style = ObjC.unwrap($.NSUserDefaults.standardUserDefaults.stringForKey('AppleInterfaceStyle'));
          const dark = argv.length > 0 ? argv[0] === 'dark' : style === 'Dark';
          $.SLSSetAppearanceThemeLegacy(dark);
          const shows = Boolean($.SLSGetAppearanceThemeLegacy());
          if (shows !== dark) {
            throw new Error(`asked for dark ${dark}, the window server shows dark ${shows}, on connection ${$.SLSMainConnectionID().toString(16)}`);
          }
        }
        """;

    /// <summary>The Mac switched to dark, or to light.</summary>
    public static Task SetAsync(OwnSession session, bool dark, CancellationToken cancel) => RunAsync(session, [dark ? "dark" : "light"], cancel);

    /// <summary>The Mac switched to what its preferences say, once a test put them back.</summary>
    public static Task PutBackAsync(OwnSession session) => RunAsync(session, [], CancellationToken.None);

    private static async Task RunAsync(OwnSession session, string[] how, CancellationToken cancel)
    {
        var script = Path.Combine(session.Temporary, "appearance.js");
        await File.WriteAllTextAsync(script, Switch, cancel).ConfigureAwait(false);
        var ran = await session.RunAsync("osascript", ["-l", "JavaScript", script, .. how], cancel: cancel).ConfigureAwait(false);
        if (ran.Exit != 0)
        {
            throw new InvalidOperationException($"The appearance did not switch: {ran.Error}");
        }
    }
}

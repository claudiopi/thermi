namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The Mac's light or dark appearance, switched as System Settings switches it: through the window server, which writes
/// <c>AppleInterfaceStyle</c> and tells every app. Written to the preferences alone, it reaches no app's AppKit.
/// </summary>
internal static class Appearance
{
    // SkyLight's own switch, which System Settings calls: dark, light, or as AppleInterfaceStyle says now, to put it back.
    private const string Switch = """
        ObjC.import('Foundation');
        function run(argv) {
          $.NSBundle.bundleWithPath('/System/Library/PrivateFrameworks/SkyLight.framework').load;
          ObjC.bindFunction('SLSSetAppearanceThemeLegacy', ['void', ['bool']]);
          const style = ObjC.unwrap($.NSUserDefaults.standardUserDefaults.stringForKey('AppleInterfaceStyle'));
          $.SLSSetAppearanceThemeLegacy(argv.length > 0 ? argv[0] === 'dark' : style === 'Dark');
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

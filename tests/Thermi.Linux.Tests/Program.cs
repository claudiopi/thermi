using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.Versioning;

// What these tests start, compositors, sockets and the service's files, is Linux's alone.
[assembly: SupportedOSPlatform("linux")]

namespace Thermi.Linux.Tests;

/// <summary>
/// The tests' program, xunit's own entry point but for a few more uses: started in a test's session, it is a program of the
/// person's that reads thermi through the SDK (<see cref="OwnSession.SdkStatusAsync"/>), the settings window's watch on the
/// desktop's look (<see cref="Window.PortalTests.WatchAsync"/>), its link to the overlay
/// (<see cref="Window.OverlayLinkTests.AnswerAsTheWindowAsync"/>, <see cref="Window.OverlayLinkTests.SendAsTheWindow"/>), its
/// map's monitors (<see cref="Acceptance.GestureTests.SayWindowMap"/>), thermi's notices with a choice that fails
/// (<see cref="Tray.NoticeClickTests.ClickTwice"/>), the window asking the overlay for its hotkeys
/// (<see cref="Acceptance.DesktopTests.AskHotkeyStatus"/>), or a busy program of the test's own (<see cref="Processes.Spinner.Run"/>).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "The entry point, which xunit would generate")]
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args is [TheSdk.Status])
        {
            return await TheSdk.AnswerAsync().ConfigureAwait(false);
        }

        if (args is [Window.OverlayLinkTests.Linked, var what, .. var thermi] && thermi.Length < 2)
        {
            return await Window.OverlayLinkTests.AnswerAsTheWindowAsync(what, thermi.FirstOrDefault()).ConfigureAwait(false);
        }

        if (Run(args) is { } ran)
        {
            return ran;
        }

        return args.Any(arg => arg is "--server" or "--internal-msbuild-node")
            ? await Xunit.MicrosoftTestingPlatform.TestPlatformTestFramework.RunAsync(args, SelfRegisteredExtensions.AddSelfRegisteredExtensions)
                .ConfigureAwait(false)
            : await Xunit.Runner.InProc.SystemConsole.ConsoleRunner.Run(args).ConfigureAwait(false);
    }

    // Each use that runs to its end on this thread, or null for none.
    private static int? Run(string[] args) => args switch
    {
        [Window.PortalTests.Watch] => Window.PortalTests.WatchAsync(),
        [Window.OverlayLinkTests.Sends, var count] => Window.OverlayLinkTests.SendAsTheWindow(int.Parse(count, CultureInfo.InvariantCulture)),
        [Tray.NoticeClickTests.Clicks] => Tray.NoticeClickTests.ClickTwice(),
        [Acceptance.GestureTests.WindowMap] => Acceptance.GestureTests.SayWindowMap(),
        [Acceptance.DesktopTests.HotkeyStatus] => Acceptance.DesktopTests.AskHotkeyStatus(),
        [Processes.Spinner.Spin] => Processes.Spinner.Run(),
        _ => null,
    };
}

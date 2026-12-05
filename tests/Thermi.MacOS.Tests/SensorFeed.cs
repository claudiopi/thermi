namespace Thermi.MacOS.Tests;

/// <summary>
/// The real <c>thermi-sensors</c> in a test's session, replaying what a Mac's IOKit answered in place of the Mac's own,
/// and serving it as <c>thermi-sensors --console</c> does, on the session's socket, the one the session names for thermi
/// and <c>thermi-cli</c> to read alone (<see cref="OwnSession.Variables"/>).
/// </summary>
internal static class SensorFeed
{
    /// <summary>A Mac mini M4 on macOS 26 at rest, read as a plain user over SSH.</summary>
    public const string MacMini = "mac-mini-m4";

    /// <summary>The same Mac with four of its ten cores loaded.</summary>
    public const string MacMiniLoaded = "mac-mini-m4-load";

    /// <summary>
    /// A MacBook Air M1, made from the Mac mini's recording, as no M1 was at hand: another chip's family with its own SMC
    /// keys, its DVFS tables in hertz, as M1 to M3 keep them, and its GPU, four cores of each kind, no fan, and a battery.
    /// </summary>
    public const string MadeM1 = "macbook-air-m1";

    /// <summary>A virtual machine of the CI's, which has no SMC, no HID sensors and no energy counters.</summary>
    public const string VirtualMachine = "macos-vm";

    /// <summary>The service replaying <paramref name="recording"/>, once it says it serves.</summary>
    public static Task<SessionProcess> ServeAsync(OwnSession session, string recording, CancellationToken cancel) =>
        ServeFromAsync(session, Built.Recording(recording), cancel);

    /// <summary>The snapshots <c>--dump</c> saved of <paramref name="recording"/>, a second each.</summary>
    public static string Snapshots(string recording) => Built.Recording(recording) + ".json";

    /// <summary>
    /// Serves the first second of <paramref name="recording"/>, every second the same, and returns its snapshot, saved as
    /// <c>--dump</c> saves it: what thermi shows of what one second reads alone then never changes, so a test compares the
    /// screen with a picture <c>thermi preview</c> paints of that snapshot.
    /// </summary>
    public static async Task<string> ServeSteadyAsync(OwnSession session, string recording, CancellationToken cancel)
    {
        var root = Path.Combine(session.Home, $"steady-{recording}");
        var first = Directory.CreateDirectory(Path.Combine(root, "0")).FullName;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Built.Recording(recording), "0")))
        {
            File.Copy(file, Path.Combine(first, Path.GetFileName(file)));
        }

        var snapshot = $"{root}.json";
        var dumped = await session.RunAsync(Built.Program("thermi-sensors"), ["--replay", root, "--dump", snapshot], cancel: cancel).ConfigureAwait(false);
        if (dumped.Exit != 0)
        {
            throw new InvalidOperationException($"thermi-sensors saved no snapshot: {dumped.Error}");
        }

        await ServeFromAsync(session, root, cancel).ConfigureAwait(false);
        return snapshot;
    }

    private static async Task<SessionProcess> ServeFromAsync(OwnSession session, string recording, CancellationToken cancel)
    {
        var service = session.Start(Built.Program("thermi-sensors"), ["--console", "--replay", recording]);
        await service.ReadyAsync(cancel).ConfigureAwait(false);
        return service;
    }
}

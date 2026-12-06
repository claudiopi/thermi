using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Updates;

/// <summary>
/// thermi's app as this process found it as it started (docs/adr/0036-mac-updates-that-go-back.md). The service swaps a new
/// version in whole by renaming the two apps, and a process keeps the files it opened, but .NET opens an assembly by its
/// path the first time code needs one: once another program is at this process's path, by its volume and inode, the
/// process runs from an app swapped away and hands over to the one in place. An app gone from its path, as one dragged to
/// the Bin, is no app to hand over to.
/// </summary>
internal sealed class AppInPlace(string program)
{
    private readonly (int Device, ulong Node)? _started = Paths.Identity(program);

    public static AppInPlace OfThisProcess() => new(NSBundle.MainBundle.ExecutablePath ?? Environment.ProcessPath ?? "");

    /// <summary>The path this process's program was started from, which names the program in place now.</summary>
    public string Program => program;

    /// <summary>The app's bundle, two folders above its program in <c>Contents/MacOS</c>.</summary>
    public string Bundle => Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(program))) ?? program;

    /// <summary>Whether another program is at this process's path now, the one the service swapped in.</summary>
    public bool Swapped => _started is { } started && Paths.Identity(program) is { } now && now != started;
}

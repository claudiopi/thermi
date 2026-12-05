using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Updates;

/// <summary>
/// thermi's app as this process found it as it started (docs/adr/0036-mac-updates-that-go-back.md). The service swaps a new
/// version in whole by renaming the two apps, and a process keeps the files it opened, but .NET opens an assembly by its
/// path the first time code needs one: once another program is at this process's path, by its volume and inode, the
/// process runs from an app swapped away and hands over to the one in place. An app gone from its path, as one dragged to
/// the Bin, is no app to hand over to.
/// </summary>
internal sealed class AppInPlace(string program, TimeProvider time)
{
    private readonly (int Device, ulong Node)? _started = Paths.Identity(program);
    private long? _seen;

    public static AppInPlace OfThisProcess(TimeProvider time) => new(NSBundle.MainBundle.ExecutablePath ?? Environment.ProcessPath ?? "", time);

    /// <summary>The path this process's program was started from, which names the program in place now.</summary>
    public string Program => program;

    /// <summary>The app's bundle, two folders above its program in <c>Contents/MacOS</c>.</summary>
    public string Bundle => Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(program))) ?? program;

    /// <summary>How long ago this process first saw another program at its path, or null while it is its own.</summary>
    public TimeSpan? SinceSwap
    {
        get
        {
            if (_started is null || Paths.Identity(program) is not { } now || now == _started)
            {
                _seen = null;
                return null;
            }

            _seen ??= time.GetTimestamp();
            return time.GetElapsedTime(_seen.Value);
        }
    }

    public bool Swapped => SinceSwap is not null;
}

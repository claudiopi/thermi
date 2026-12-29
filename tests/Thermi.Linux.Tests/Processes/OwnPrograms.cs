namespace Thermi.Linux.Tests.Processes;

/// <summary>
/// The programs a test makes and then runs, never held open to write by this process: a process another test forks meanwhile
/// keeps that descriptor until it execs, and Linux refuses to exec the file till then (ETXTBSY), even once closed here.
/// </summary>
internal static class OwnPrograms
{
    private static readonly string StandIn = Path.Combine(Built.Root, "tests", "Thermi.Linux.Tests", "Processes", "stand-in.sh");

    /// <summary>
    /// A program at <paramref name="path"/> that runs the shell's <paramref name="lines"/>, with <c>$0</c> its path.
    /// </summary>
    public static string Script(string path, string lines)
    {
        // A Windows checkout leaves carriage returns in a test's text, which the shell takes as part of the line.
        File.WriteAllText(path + ".sh", lines.ReplaceLineEndings("\n") + "\n");
        File.CreateSymbolicLink(path, StandIn);
        return path;
    }

    public static async Task<string> CopyAsync(OwnSession session, string program, string copy, CancellationToken cancel)
    {
        var copied = await session.RunAsync("cp", [program, copy], cancel: cancel);
        Assert.True(copied.Exit == 0, copied.Error);
        return copy;
    }
}

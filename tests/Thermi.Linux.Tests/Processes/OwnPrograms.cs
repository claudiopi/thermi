namespace Thermi.Linux.Tests.Processes;

/// <summary>
/// The programs a test makes and then runs. This process never holds one open to write: a process another test starts at
/// that moment takes the descriptor with it until its own program runs, and Linux runs no file open to write, "Text file
/// busy", however long ago this process closed it.
/// </summary>
internal static class OwnPrograms
{
    private static readonly string StandIn = Path.Combine(Built.Root, "tests", "Thermi.Linux.Tests", "Processes", "stand-in.sh");

    /// <summary>
    /// A program at <paramref name="path"/> that runs the shell's <paramref name="lines"/>, with <c>$0</c> its path: a link to
    /// the repo's <c>stand-in.sh</c>, which no test writes, and which reads them from the file beside the link.
    /// </summary>
    public static string Script(string path, string lines)
    {
        // The shell takes a carriage return, as a checkout on Windows leaves in a test's text, for part of the line.
        File.WriteAllText(path + ".sh", lines.ReplaceLineEndings("\n") + "\n");
        File.CreateSymbolicLink(path, StandIn);
        return path;
    }

    /// <summary><paramref name="program"/> copied to <paramref name="copy"/> by <c>cp</c>, which alone holds the copy open.</summary>
    public static async Task<string> CopyAsync(OwnSession session, string program, string copy, CancellationToken cancel)
    {
        var copied = await session.RunAsync("cp", [program, copy], cancel: cancel);
        Assert.True(copied.Exit == 0, copied.Error);
        return copy;
    }
}

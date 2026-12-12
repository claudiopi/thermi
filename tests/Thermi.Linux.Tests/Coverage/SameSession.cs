namespace Thermi.Linux.Tests.Coverage;

/// <summary>
/// What gives a process the tests' session as <c>getsid</c> answers it to itself, which coverage's lock needs of every
/// process that writes thermi's hits: the README beside it says why.
/// </summary>
internal static class SameSession
{
    /// <summary>The shim the build puts beside the tests, preloaded, and the session it answers: the tests' own.</summary>
    public static IReadOnlyDictionary<string, string> Variables { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["LD_PRELOAD"] = Path.Combine(AppContext.BaseDirectory, "libsamesession.so"),
        ["THERMI_TESTS_SESSION"] = Session(),
    };

    // The fourth field after the program's name, which may hold a ')' of its own.
    private static string Session()
    {
        var stat = File.ReadAllText("/proc/self/stat");
        return stat[(stat.LastIndexOf(')') + 2)..].Split(' ')[3];
    }
}

namespace Thermi.App.Window;

/// <summary>
/// What About's third-party notices open: the copy installed with the programs, which lists what this version ships with
/// each license's text, or else the notices at this version's tag.
/// </summary>
internal static class InstalledNotices
{
    private const string Name = "THIRD-PARTY-NOTICES.md";

    /// <summary>
    /// The copy in <paramref name="programs"/>, the running program's folder, as every Windows install puts it in a
    /// version's folder; or in share/doc/thermi beside the lib/thermi that holds it, as a Linux package installs it.
    /// </summary>
    public static string Of(string programs, string version)
    {
        string[] folders = [programs, Path.Combine(programs, "..", "..", "share", "doc", "thermi")];
        return folders.Select(folder => Path.GetFullPath(Path.Combine(folder, Name))).FirstOrDefault(File.Exists)
            ?? $"{PageBridge.Repository}/blob/v{version}/{Name}";
    }
}

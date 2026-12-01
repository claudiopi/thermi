namespace Thermi.App.Logging;

/// <summary>
/// The user's application data folders, the environment's first, so a test or a person trying a build gives that thermi a
/// profile of its own and never touches the installed thermi's settings or logs. A Mac keeps both application data folders
/// in the home's <c>Library/Application Support</c>, where .NET would answer Linux's, and its logs apart.
/// </summary>
internal static class UserFolders
{
    public static string Roaming => Of("APPDATA", Environment.SpecialFolder.ApplicationData);

    public static string Local => Of("LOCALAPPDATA", Environment.SpecialFolder.LocalApplicationData);

    /// <summary>
    /// Where Linux keeps what a program leaves of its own, as logs: <c>$XDG_STATE_HOME</c>, or <c>~/.local/state</c> where it
    /// is unset or no absolute path, which the XDG spec says to ignore, as one would land in whatever folder thermi started in.
    /// </summary>
    public static string State => Environment.GetEnvironmentVariable("XDG_STATE_HOME") is { Length: > 0 } named && Path.IsPathFullyQualified(named)
        ? named
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");

    /// <summary>
    /// Where a Mac keeps a program's logs, which Console shows: <c>~/Library/Logs</c>, or <c>$LOCALAPPDATA</c>, where Windows'
    /// logs go too, when the environment names it.
    /// </summary>
    public static string MacLogs => Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } named
        ? named
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs");

    private static string Of(string variable, Environment.SpecialFolder folder) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } named ? named
        : OperatingSystem.IsMacOS() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
        : Environment.GetFolderPath(folder);
}

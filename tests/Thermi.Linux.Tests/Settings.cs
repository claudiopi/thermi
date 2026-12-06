using Thermi.App.SettingsFile;
using Thermi.Core.Settings;

namespace Thermi.Linux.Tests;

/// <summary>A session's settings file, where thermi, its window and <c>thermi-cli</c> read it: under the session's <c>~/.config</c>.</summary>
internal static class Settings
{
    public static string PathOf(OwnSession session) => ConfigStore.PathIn(session.Variables["XDG_CONFIG_HOME"]);

    /// <summary>
    /// The settings, moved into place whole, as thermi and <c>thermi-cli</c> move theirs. Written in place, a busy runner may hold
    /// the file empty past what thermi waits for a save to finish, so thermi reads one edit as two, the defaults and then the
    /// edit, and a test that waits for each edit's <c>edit-applied</c> takes the second for its next edit's.
    /// </summary>
    public static async Task WriteAsync(OwnSession session, ThermiConfig config, CancellationToken cancel)
    {
        var file = PathOf(session);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var beside = file + ".test";
        await File.WriteAllTextAsync(beside, ThermiConfigJson.Write(config), cancel).ConfigureAwait(false);
        File.Move(beside, file, overwrite: true);
    }

    /// <summary>
    /// The settings a new file holds, where the session has none yet, so thermi starts as any start after its first. A first
    /// start opens the settings window on the welcome where the overlay is installed, as the person's does: its WebKit window
    /// would cover what a test looks at and load a busy runner's CPU. A test of the first start starts thermi without this.
    /// </summary>
    public static async Task AfterTheFirstAsync(OwnSession session, CancellationToken cancel)
    {
        if (!File.Exists(PathOf(session)))
        {
            await WriteAsync(session, ThermiConfig.New, cancel).ConfigureAwait(false);
        }
    }

    public static async Task<ThermiConfig> ReadAsync(OwnSession session, CancellationToken cancel)
    {
        var (config, problem) = ThermiConfigJson.Read(await File.ReadAllTextAsync(PathOf(session), cancel).ConfigureAwait(false));
        return problem is null ? config : throw new InvalidOperationException($"The settings did not read: {problem}");
    }
}

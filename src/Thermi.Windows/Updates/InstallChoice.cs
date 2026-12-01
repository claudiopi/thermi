using Microsoft.Win32;
using Thermi.Core.Updates;

namespace Thermi.Windows.Updates;

/// <summary>
/// Whether the person who installed thermi let it check for updates (docs/specs/004-updates, R36): the value the MSI wrote
/// under the machine's key, or the user's own in a per-user install, which About turns back on.
/// </summary>
internal static class InstallChoice
{
    /// <summary>The elevated mode's verb that turns a machine install's checks back on.</summary>
    public const string Verb = "updates-on";

    public static object? Read(bool perUser)
    {
        using var key = Hive(perUser).OpenSubKey(UpdatePolicy.InstallKey);
        return key?.GetValue(UpdatePolicy.UpdatesValue);
    }

    /// <summary>
    /// Writes the choice on, as the box checked would, and nothing else: the machine's key only an administrator writes, so
    /// a machine install's runs as SYSTEM through the elevated mode.
    /// </summary>
    public static void TurnOn(bool perUser)
    {
        using var key = Hive(perUser).CreateSubKey(UpdatePolicy.InstallKey);
        key.SetValue(UpdatePolicy.UpdatesValue, 1, RegistryValueKind.DWord);
    }

    private static RegistryKey Hive(bool perUser) => perUser ? Registry.CurrentUser : Registry.LocalMachine;
}

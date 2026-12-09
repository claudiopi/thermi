using Microsoft.Win32;
using Thermi.Core.Updates;

namespace Thermi.Windows.Updates;

/// <summary>
/// The install's choices of updates (docs/adr/0042-one-switch-turns-updates-on-and-off.md,
/// docs/adr/0046-the-person-picks-the-update-channel.md): whether thermi updates itself and its channel, under the
/// machine's key, which only the elevated mode writes, or the user's own in a per-user install. Each verb writes one value.
/// </summary>
internal static class InstallChoice
{
    public const string On = "updates-on";

    public const string Off = "updates-off";

    public const string Beta = "channel-beta";

    public const string Stable = "channel-stable";

    public static readonly IReadOnlyList<string> Verbs = [On, Off, Beta, Stable];

    /// <summary>The install's <c>Updates</c> and <c>UpdateChannel</c> values, as read.</summary>
    public static (object? Updates, object? Channel) Read(bool perUser) => Read(Hive(perUser));

    /// <summary>As <see cref="Read(bool)"/>, under <paramref name="hive"/>'s <see cref="UpdatePolicy.InstallKey"/>.</summary>
    public static (object? Updates, object? Channel) Read(RegistryKey hive)
    {
        using var key = hive.OpenSubKey(UpdatePolicy.InstallKey);
        return (key?.GetValue(UpdatePolicy.UpdatesValue), key?.GetValue(UpdatePolicy.ChannelValue));
    }

    /// <summary>The verb that turns updates <paramref name="on"/> or off.</summary>
    public static string Switch(bool on) => on ? On : Off;

    /// <summary>The verb that picks the beta channel, or else stable.</summary>
    public static string Channel(bool beta) => beta ? Beta : Stable;

    /// <summary>Writes the one value <paramref name="verb"/> names, as the MSI's box would, the person's own in a per-user install.</summary>
    public static void Write(bool perUser, string verb) => Write(Hive(perUser), verb);

    /// <summary>
    /// Writes <paramref name="verb"/>'s value under <paramref name="hive"/>'s <see cref="UpdatePolicy.InstallKey"/>, and
    /// nothing else: <c>Updates</c> 1 or 0, or <c>UpdateChannel</c> beta or stable.
    /// </summary>
    public static void Write(RegistryKey hive, string verb)
    {
        if (!Verbs.Contains(verb, StringComparer.Ordinal))
        {
            throw new ArgumentOutOfRangeException(nameof(verb), verb, "No choice of updates has this verb.");
        }

        using var key = hive.CreateSubKey(UpdatePolicy.InstallKey);
        if (verb is On or Off)
        {
            key.SetValue(UpdatePolicy.UpdatesValue, verb == On ? 1 : 0, RegistryValueKind.DWord);
        }
        else
        {
            key.SetValue(UpdatePolicy.ChannelValue, verb == Beta ? Manifest.Beta : Manifest.Stable, RegistryValueKind.String);
        }
    }

    private static RegistryKey Hive(bool perUser) => perUser ? Registry.CurrentUser : Registry.LocalMachine;
}

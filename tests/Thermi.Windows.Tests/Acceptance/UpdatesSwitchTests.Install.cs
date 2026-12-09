using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Win32;
using Thermi.Core.Bridge;
using Thermi.Core.Updates;
using Thermi.Windows.Commands;
using Thermi.Windows.Updates;

namespace Thermi.Windows.Tests.Acceptance;

// The install's choice of updates and its channel, which the switch writes, under keys of the test's own in place of the
// machine's and the person's.
public sealed partial class UpdatesSwitchTests : IDisposable
{
    private readonly string _keys = @"Software\thermi-tests\updates-switch-" + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_keys, throwOnMissingSubKey: false);

    // A5: a machine install's change runs the elevated mode behind its prompt, which writes the one value its verb names
    // and keeps the others; a refused prompt or a key the mode cannot write changes nothing. A per-user install writes the
    // person's own value with no prompt. A policy's value, or the switch off for the channel, refuses with no prompt, and
    // a change to what already is asks none. The install's values before and after are "name=value", "-" for none.
    [Theory] // Rows: each is one kind of change A5 names, or one reason it is refused or asks no prompt
    [InlineData("machine", "SensorsOnly=1", "-", "yes", "off", UpdatesChange.Done, "SensorsOnly=1 Updates=0")]
    [InlineData("machine", "Updates=0", "-", "yes", "on", UpdatesChange.Done, "Updates=1")]
    [InlineData("machine", "-", "-", "yes", "beta", UpdatesChange.Done, "UpdateChannel=beta")]
    [InlineData("machine", "UpdateChannel=beta Updates=1", "-", "yes", "stable", UpdatesChange.Done, "UpdateChannel=stable Updates=1")]
    [InlineData("machine", "-", "-", "no", "off", UpdatesChange.Cancelled, "-")]
    [InlineData("machine", "-", "-", "fails", "beta", UpdatesChange.Failed, "-")]
    [InlineData("user", "Updates=1", "-", "-", "off", UpdatesChange.Done, "Updates=0")]
    [InlineData("user", "Updates=0", "-", "-", "on", UpdatesChange.Done, "Updates=1")]
    [InlineData("user", "-", "-", "-", "beta", UpdatesChange.Done, "UpdateChannel=beta")]
    [InlineData("machine", "-", "Updates=1", "-", "off", UpdatesChange.Refused, "-")]
    [InlineData("machine", "-", "UpdateChannel=stable", "-", "beta", UpdatesChange.Refused, "-")]
    [InlineData("machine", "Updates=0", "-", "-", "beta", UpdatesChange.Refused, "Updates=0")]
    [InlineData("machine", "Updates=0", "-", "-", "off", UpdatesChange.Done, "Updates=0")]
    public async Task TheUpdatesSwitchWritesTheInstallsChoice(
        string install, string before, string policy, string prompt, string change, UpdatesChange ends, string after)
    {
        var perUser = install == "user";
        using var machine = Registry.CurrentUser.CreateSubKey(_keys + @"\machine");
        using var user = Registry.CurrentUser.CreateSubKey(_keys + @"\user");
        Lay(perUser ? user : machine, before);
        var policies = Values(policy);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var prompts = 0;
        var reach = new UpdatesReach(
            () =>
            {
                var (updates, channel) = InstallChoice.Read(perUser ? user : machine);
                return UpdatePolicy.Of(
                    built: true,
                    policies.GetValueOrDefault(UpdatePolicy.UpdatesValue),
                    policies.GetValueOrDefault(UpdatePolicy.ChannelValue),
                    updates,
                    channel);
            },
            () => new UpdateState(),
            _ => { },
            perUser,
            verb => InstallChoice.Write(user, verb),
            async verb =>
            {
                prompts++;
                using var readOnly = Registry.CurrentUser.OpenSubKey(_keys + @"\machine", writable: false)!;
                var services = new CommandLineTests.FakeServices("R", starts: false);
                var parts = new ElevatedParts(services, _ => throw new InvalidOperationException("No driver here."))
                {
                    Machine = prompt == "fails" ? readOnly : machine,
                };
                return prompt == "no" ? null : await Elevated.RunAsync(verb, parts, time);
            });
        var updates = new WindowUpdates(time, NullLogger.Instance, reach);

        var answer = change is "on" or "off" ? await updates.SetAutoUpdates(change == "on") : await updates.SetChannel(change == "beta");

        var asked = perUser || prompt == "-" ? 0 : 1;
        Assert.Equal((ends, asked), (answer, prompts));
        Assert.Equal((perUser ? "-" : after, perUser ? after : "-"), (Shown(machine), Shown(user)));
    }

    // Values as "name=value", a number where it is one, as the MSI writes Updates and SensorsOnly as DWORDs.
    private static Dictionary<string, object> Values(string described) =>
        described == "-"
            ? []
            : described.Split(' ').Select(pair => pair.Split('=')).ToDictionary(
                pair => pair[0],
                pair => int.TryParse(pair[1], CultureInfo.InvariantCulture, out var number) ? (object)number : pair[1],
                StringComparer.Ordinal);

    private static void Lay(RegistryKey hive, string before)
    {
        using var key = hive.CreateSubKey(UpdatePolicy.InstallKey);
        foreach (var (name, value) in Values(before))
        {
            key.SetValue(name, value);
        }
    }

    private static string Shown(RegistryKey hive)
    {
        using var key = hive.OpenSubKey(UpdatePolicy.InstallKey);
        if (key is null || key.ValueCount == 0)
        {
            return "-";
        }

        return string.Join(' ', key.GetValueNames().Order(StringComparer.Ordinal).Select(name => $"{name}={key.GetValue(name)}"));
    }
}

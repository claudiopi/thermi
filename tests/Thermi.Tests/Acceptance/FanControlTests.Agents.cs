using System.Text.Json.Nodes;
using Thermi.App.Logging;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Fans;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Acceptance;

/// <summary>The agents' fans: <c>thermi-cli fans</c>, which reads them, and <c>fans full</c>, all an agent may ask of them.</summary>
public sealed partial class FanControlTests
{
    // A service whose fans are held, on Auto, stalled and not offered. In R20's order, from a network logon, elevated, while
    // agents only read and while fan control is off, fans full is refused and the service is asked nothing but a read; let,
    // it asks every held fan at 100 % for its minutes, 10 when none. fans answers every fan each time, against its schema,
    // and the agents' log says each fans full; the first waits for the board the service opens as it is asked, and one that
    // does not open within 2 s says so. The door's own judgment of a network logon refuses too, and with no door or a broken
    // settings file nothing is set. The MCP tools answer as the commands, and a Mac's fans are read, never set.
    [Fact]
    public async Task AgentsOnlyRunTheFansFaster()
    {
        using var rig = new AgentRig();
        var log = Path.Combine(Path.GetDirectoryName(rig.Folder.File)!, "thermi-agents.log");
        var readOnly = new ThermiConfig { Agents = AgentAccess.Read };
        (ThermiConfig Settings, bool Remote, bool Raised, bool On, Refusal? Refusal)[] rows =
        [
            (readOnly, true, true, true, Refusal.RemoteReadsOnly),
            (readOnly, false, true, true, Refusal.RaisedReadsOnly),
            (readOnly, false, false, true, Refusal.AgentsReadOnly),
            (new ThermiConfig(), false, false, false, Refusal.FansOff),
            (new ThermiConfig(), false, false, true, null),
        ];

        JsonObject made = [];
        rig.Opening = 2;
        using (var logs = ThermiLog.Create(log, rig.Folder.Clock, trace: false))
        {
            rig.Log = logs.CreateLogger("Thermi.Cli");
            foreach (var (settings, remote, raised, on, refusal) in rows)
            {
                rig.Folder.Write(ThermiConfigJson.Write(settings));
                (rig.Remote, rig.Raised, rig.Fans) = (remote, raised, AgentsFans(on));
                var fans = await rig.RunAsync("fans");
                Assert.Equal((0, on, 4), (fans.Exit, (bool)fans.Json["on"]!, fans.Json["fans"]!.AsArray().Count));
                var full = await rig.RunAsync("fans", "full", "--minutes", "5");
                Assert.Equal((refusal is null ? 0 : 1, refusal is { } refused ? Texts.Key(refused) : null), (full.Exit, (string?)full.Json["refusal"]));
                made = full.Json;
            }
        }

        rig.Log = null;
        Assert.Equal([5], rig.FanMessages.Where(message => message.Kind == FanMessageKind.Full).Select(message => message.Minutes));
        Assert.Equal([IntelControl], made["fans"]!.AsArray().Select(fan => (string?)fan));
        var lines = AgentsLog.Lines(log);
        Assert.Equal(rows.Length - 1, lines.Count(line => line.Contains("An agent's fans full was refused", StringComparison.Ordinal)));
        Assert.Equal(
            ["every held fan at 100 % for 5 minutes"],
            AgentActivity.Changes(lines).Where(change => change.Did == AgentDid.FansFull).Select(change => change.What));
        Assert.Equal(2, (await rig.RunAsync("fans", "full", "--minutes", "61")).Exit);
        rig.Opening = 100;
        var asked = rig.Folder.Clock.GetUtcNow();
        var opening = (await rig.RunAsync("fans")).Json;
        var waited = rig.Folder.Clock.GetUtcNow() - asked;
        Assert.Equal((true, 0, true), ((bool?)opening["opening"], opening["fans"]!.AsArray().Count, waited >= TimeSpan.FromSeconds(2)));
        rig.Opening = 0;

        // The door judges a network logon by its token too; with no door, or a broken settings file, nothing is set.
        rig.DoorReadsOnly = true;
        Assert.Equal(Texts.Key(Refusal.RemoteReadsOnly), (string?)(await rig.RunAsync("fans", "full")).Json["refusal"]);
        (rig.DoorReadsOnly, rig.Fans) = (false, null);
        Assert.Equal((3, 3), ((await rig.RunAsync("fans")).Exit, (await rig.RunAsync("fans", "full")).Exit));
        rig.Folder.Write("{");
        Assert.Equal(4, (await rig.RunAsync("fans", "full")).Exit);
        rig.Fans = AgentsFans(on: true);
        rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));

        await McpSession.RunAsync(rig, async session =>
        {
            var (_, read) = await session.CallAsync("fans");
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse((await rig.RunAsync("fans")).Out), JsonNode.Parse(read)));
            Assert.True((await session.CallAsync("fans_full", new() { ["minutes"] = 0 })).Error);
            Assert.False((await session.CallAsync("fans_full")).Error);
        });
        Assert.Equal([5, null], rig.FanMessages.Where(message => message.Kind == FanMessageKind.Full).Select(message => message.Minutes));

        // A Mac's service sets no fan: each reads its speed, offered to no one, and fans full finds fan control off.
        (rig.Os, rig.Fans, rig.Sensors) = (HostOs.MacOS, null, () => new RecordedFeed(TestRecordings.Series(TestRecordings.MacMini)));
        var mac = (await rig.RunAsync("fans")).Json;
        Assert.All(mac["fans"]!.AsArray(), fan => Assert.Equal(("mac", true), ((string?)fan!["refusal"], (double?)fan["speed"] > 0)));
        Assert.Equal(Texts.Key(Refusal.FansOff), (string?)(await rig.RunAsync("fans", "full")).Json["refusal"]);
        rig.Sensors = () => new RecordedFeed([], ServiceState.Stopped);
        Assert.Equal(3, (await rig.RunAsync("fans")).Exit);
    }

    // The board's first header held on Balanced, the GPU's cooler on Auto, a header that stalled and one no fan of thermi's.
    private static FanView AgentsFans(bool on) => new(on)
    {
        Fans =
        [
            new FanViewFan(IntelControl, "Fan #2")
            {
                Speed = 1220, Duty = 55, Choice = new FanChoice { Mode = FanMode.Balanced }, Curve = [new(60, 35), new(100, 100)], Floor = 35,
                State = on ? FanState.Held : FanState.Auto,
            },
            new FanViewFan(GpuControl, "GPU Fan 1") { Speed = 0, Duty = 0 },
            new FanViewFan(WrongWayControl, "Fan #4") { Speed = 0, Duty = 40, Floor = 30, State = FanState.Stalled, Stalled = true },
            new FanViewFan(EmptyControl, "Fan #1") { Refusal = FanRefusal.NotOnAllowList },
        ],
    };
}

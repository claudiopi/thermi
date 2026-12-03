using System.Text.Json.Nodes;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Contract;

namespace Thermi.MacOS.Tests.Acceptance;

public sealed partial class AgentTests
{
    private const string Resize = """{"kind":"overlay","overlay":0,"field":"size","value":1.25}""";

    // Spec 008, A40: from a login over SSH, as sshd's variables tell it, thermi-cli and its MCP server read as at the Mac,
    // and every write is refused for where it comes from, never as a stopped service, leaving the settings as they were.
    // That the login's own session tells it once the variables are gone only a login of sshd's shows: A9's row over SSH.
    [Fact(Timeout = Bound.Test)]
    public async Task TheCliOnlyReadsOverSsh()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        await SensorFeed.ServeAsync(session, SensorFeed.MacMini, cancel);
        var ssh = new Dictionary<string, string> { ["SSH_CONNECTION"] = "192.0.2.10 50022 192.0.2.20 22" };
        var settings = Path.Combine(session.Home, "Library", "Application Support", "thermi", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        var before = ThermiConfigJson.Write(ThermiConfig.New);
        await File.WriteAllTextAsync(settings, before, cancel);

        var status = await session.RunAsync("thermi-cli", ["status", "--schema", "1"], ssh, cancel);
        var edit = await session.RunAsync("thermi-cli", ["edit", Resize], ssh, cancel);
        var mcp = session.Start("thermi-cli", ["mcp"], ssh);
        await HelloAsync(mcp, cancel);
        var read = await CallAsync(mcp, 2, "status", new JsonObject(), cancel);
        var write = await CallAsync(mcp, 3, "edit", new JsonObject { ["edit"] = JsonNode.Parse(Resize) }, cancel);
        var served = await mcp.ToEndAsync(cancel);

        var refused = Assert.Single(write["content"]!.AsArray())!["text"]!.GetValue<string>();
        Assert.Equal((0, 1, true, 0), (status.Exit, edit.Exit, (bool?)write["isError"], served.Exit));
        Assert.Equal(before, await File.ReadAllTextAsync(settings, cancel));
        Assert.All([edit.Out, refused.Split('\n')[^1]], answer => Assert.Equal(Texts.Key(Refusal.RemoteReadsOnly), (string?)JsonNode.Parse(answer)!["refusal"]));
        var stopped = AgentStatus.Said(AgentProblem.ServiceStopped, os: HostOs.MacOS).Cause;
        Assert.All([edit.Error, refused], said => Assert.DoesNotContain(stopped, said, StringComparison.Ordinal));
        Assert.NotEqual(true, (bool?)read["isError"]);
        Assert.Empty(SchemaCheck.Findings(AgentSchemas.Current["status"], JsonNode.Parse((string)read["content"]![0]!["text"]!)));
        Assert.Empty(SchemaCheck.Findings(AgentSchemas.Current["status"], JsonNode.Parse(status.Out)));
    }
}

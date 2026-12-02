using System.Text.Json.Nodes;
using Thermi.Core.Settings;

namespace Thermi.Tests.Acceptance;

public sealed partial class AgentCommandTests
{
    // The apps running with a window, each program once whatever its processes and the case of their names, in the order of
    // their names: a game Windows knows by one of its processes, a player marked without .exe, and a program it could not
    // name left out.
    [Fact]
    public async Task AgentsListTheAppsTheyMayMark()
    {
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig { FpsApps = ["mpv"] }));
        _rig.RunningApps =
        [
            new("mpv.exe", KnownGame: false), new("Game.exe", KnownGame: false), new("MPV.EXE", KnownGame: false), new(null, KnownGame: false),
            new("game.exe", KnownGame: true), new("vlc.exe", KnownGame: false),
        ];

        var listed = await _rig.RunAsync("apps");

        Assert.Equal(["Game.exe game", "mpv.exe marked", "vlc.exe"], Apps(listed.Json));

        static string[] Apps(JsonNode answer)
        {
            return
            [
                .. answer["apps"]!.AsArray().Select(app =>
                    $"{app!["name"]}{((bool)app["knownGame"]! ? " game" : "")}{((bool)app["marked"]! ? " marked" : "")}"),
            ];
        }
    }
}

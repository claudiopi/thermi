using Thermi.App.Archive;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Games;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;
using Thermi.Tests.Contract;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// <c>thermi-cli games</c> (<c>docs/specs/020-game-sessions/spec.md</c>, R8, R9 and R11): the sessions kept, read with
/// neither the sensors nor thermi running, on the rig's clock, 15:30:45 UTC.
/// </summary>
public sealed class AgentGamesTests : IDisposable
{
    private readonly AgentRig _rig = new() { Sensors = () => new RecordedFeed([], ServiceState.Stopped) };

    public void Dispose() => _rig.Dispose();

    // Sessions of two games over two months, one of them 40 days old and one written twice, as a power cut may leave it: the
    // last 30 days by default, newest first, each once; a game by part of its name or its program's, in any case; a span
    // asked; a span that is none; and a Mac, which reads no frames.
    [Theory]
    [InlineData(0, "Zwift,Cyberpunk 2077,Zwift")]
    [InlineData(0, "Cyberpunk 2077", "CYBERPUNK2077")]
    [InlineData(0, "Zwift,Zwift,Zwift", "zwift", "--last", "60d")]
    [InlineData(2, "", "--from", "2026-12-01T12:00", "--to", "2026-12-01T10:00")]
    [InlineData(0, "", "--os", "macOS")]
    public async Task GamesAnswersTheSessions(int exit, string games, params string[] args)
    {
        var now = _rig.Folder.Clock.GetUtcNow();
        _rig.Os = args.Contains("--os") ? HostOs.MacOS : HostOs.Windows;
        string[] asked = [.. args.TakeWhile(arg => arg != "--os")];
        if (_rig.Os != HostOs.MacOS)
        {
            Directory.CreateDirectory(_rig.HistoryFolder);
            (string, string, double)[] kept =
            [
                ("Zwift", "ZwiftApp.exe", 40), ("Zwift", "ZwiftApp.exe", 3), ("Cyberpunk 2077", "Cyberpunk2077.exe", 2),
                ("Zwift", "ZwiftApp.exe", 3), ("Zwift", "ZwiftApp.exe", 0.1),
            ];
            foreach (var (game, program, daysAgo) in kept)
            {
                var start = now.AddDays(-daysAgo);
                var session = new GameSession(game, program, start, start.AddHours(1), 3500, 61.2, 40.5) { OnePercentLow = 48.1, CpuTemperature = 71 };
                GameFiles.Append(_rig.HistoryFolder, session);
            }
        }

        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));

        var end = await _rig.RunAsync(["games", .. asked]);

        Assert.Equal(exit, end.Exit);
        if (exit != 0)
        {
            Assert.Equal("", end.Out);
            return;
        }

        var answer = end.Json;
        Assert.Empty(SchemaCheck.Findings(AgentSchemas.Current["games"], answer));
        var sessions = answer["sessions"]!.AsArray().Select(session => session!.AsObject()).ToList();
        Assert.Equal(games, string.Join(',', sessions.Select(session => (string)session["game"]!)));
        Assert.Equal(sessions.OrderByDescending(session => (DateTimeOffset)session["start"]!), sessions);
        Assert.Equal(_rig.Os != HostOs.MacOS, (bool)answer["frames"]!);
    }
}

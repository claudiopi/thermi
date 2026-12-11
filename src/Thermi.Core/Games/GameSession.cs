using System.Text;
using System.Text.Json;
using Thermi.Core.Agents;

namespace Thermi.Core.Games;

/// <summary>
/// A game's session as thermi keeps it once it ends: the game, named by its folder in its library or else by its program;
/// the program; when it started and ended, in UTC; the seconds it was the game; its average FPS, 1 % low and longest frame;
/// and the highest CPU and GPU temperature and their average power, in the agents' units, each left out where nothing
/// read it.
/// </summary>
public sealed record GameSession(string Game, string Program, DateTimeOffset Start, DateTimeOffset End, int Played, double Fps, double LongestFrame)
{
    public double? OnePercentLow { get; init; }

    public double? CpuTemperature { get; init; }

    public double? GpuTemperature { get; init; }

    public double? CpuPower { get; init; }

    public double? GpuPower { get; init; }

    /// <summary>The session as one line of its month's file, with its line's end.</summary>
    public byte[] Line() => Encoding.UTF8.GetBytes(AgentJson.Write(this) + "\n");

    /// <summary>The sessions a month's file holds, each line that does not read as one skipped, as a line a power cut cut short.</summary>
    public static List<GameSession> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Parsed).OfType<GameSession>()];
    }

    private static GameSession? Parsed(string line)
    {
        try
        {
            // The generated reader lets a missing string through as null, whatever the type says.
            return JsonSerializer.Deserialize(line, AgentJsonContext.Default.GameSession) is { Game: not null, Program: not null } session
                && session.End >= session.Start && session.Played > 0
                ? session
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

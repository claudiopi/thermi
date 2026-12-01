using Thermi.Core.Settings;

namespace Thermi.Core.Frames;

/// <summary>What the person chose of FPS: whether it reads any app, not only a game, and the programs marked to read as games.</summary>
public sealed record GameChoice(bool AnyApp, IReadOnlyList<string> Marked)
{
    public static GameChoice OnlyGames { get; } = new(false, []);

    public static GameChoice Of(ThermiConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new GameChoice(config.FpsAnyApp, config.FpsApps ?? []);
    }

    public bool Marks(string? program) => program is not null && Marked.Any(each => GameApps.Same(each, program));
}

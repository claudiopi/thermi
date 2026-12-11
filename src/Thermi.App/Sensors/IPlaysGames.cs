using Thermi.Core.Games;

namespace Thermi.App.Sensors;

/// <summary>A feed that picks the game, which tells the one it picked last, for the game's session the history keeps.</summary>
public interface IPlaysGames
{
    /// <summary>The game picked last, or null for none, or where the feed picks none, as the window's and thermi-cli's.</summary>
    PlayedGame? Played { get; }
}

using Thermi.Core.Frames;

namespace Thermi.Core.Games;

/// <summary>The game <see cref="FrontGame"/> picked: its process, and what the OS says of its program.</summary>
public readonly record struct PlayedGame(int Process, AppName Name);

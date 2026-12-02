namespace Thermi.Core.Frames;

/// <summary>
/// What the OS says of an app that presents: its program's name, as the person marks it, for the process that shows its
/// window, and whether the OS knows it as a game. A program it cannot name has none, and is no game.
/// </summary>
public readonly record struct AppName(string? Program, bool KnownGame);

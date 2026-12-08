using Thermi.Core.Frames;

namespace Thermi.App.Sensors;

/// <summary>
/// What a desktop says of its apps, from which <see cref="FrontGame"/> tells the game: the window in front, the windows an
/// app that presents shows, and its program's name. Each is asked at most once a second, from the thread that reads the
/// sensors.
/// </summary>
internal interface IFrontApps
{
    /// <summary>The window in front, its process, monitor and whether it fills it; null for none, the desktop's or thermi's.</summary>
    FrontWindow? Front();

    /// <summary>The windows the process that presents shows on screen, or the one that started it, as a browser's child.</summary>
    IReadOnlyList<AppWindow> Windows(FrameRate rate);

    /// <summary>The program that shows the app's window, and whether the PC knows it as a game.</summary>
    AppName NameOf(FrameRate rate);

    /// <summary>Why the desktop tells no window in front, as with GNOME's extension of an earlier protocol; null where it tells them.</summary>
    FrameBlock? Blocked { get; }
}

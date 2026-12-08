using Microsoft.Extensions.Logging;
using Thermi.App.Sensors;
using Thermi.Core.Frames;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;
using Thermi.Linux.Overlay;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Agents;

/// <summary>
/// The sensors of the settings window and <c>thermi-cli</c>, with the game the running overlay picked, as only it may ask
/// the desktop which window is in front. With no overlay, or one of a version before, no game is in front.
/// </summary>
internal sealed class OverlayGame
{
    // The one cause the overlay may answer below 0, as GameFeed.Answer says it: any other is no overlay's.
    private const int SignInAgain = -(int)FrameBlock.SignInAgain;

    private volatile int _game;
    private int _asking;

    /// <summary><c>thermi-cli</c>'s, which reads once and so waits for the overlay's answer.</summary>
    public static GameFeed Feed(TimeProvider time, ILogger log) => new(new SocketFeed(time, log)) { Told = Ask };

    /// <summary>
    /// The window's, which never waits on the bus: an overlay that answers late, or a program that holds its name and
    /// never does, would stop the page. It reads the answer to the ask before, a second late.
    /// </summary>
    public static GameFeed WindowFeed(TimeProvider time, ILogger log)
    {
        var last = new OverlayGame();
        return new(new SocketFeed(time, log)) { Told = last.Last };
    }

    // Any program of the session may own the name while no overlay runs: only an answer of the method's shape is read.
    private static int? Ask()
    {
        using var answer = SessionBus.Call(ShellLink.Name, OverlayObject.Path, OverlayObject.Name, OverlayObject.Game);
        if (answer?.GetTypeString() != "(i)")
        {
            return null;
        }

        using var game = answer.GetChildValue(0);
        return game.GetInt32() is var told && (told > 0 || told == SignInAgain) ? told : null;
    }

    private int? Last()
    {
        if (Interlocked.Exchange(ref _asking, 1) == 0)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    _game = Ask() ?? 0;
                }
                finally
                {
                    Volatile.Write(ref _asking, 0);
                }
            });
        }

        return _game != 0 ? _game : null;
    }
}

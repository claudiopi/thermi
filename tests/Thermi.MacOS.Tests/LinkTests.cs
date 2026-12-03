using System.Net.Sockets;
using Thermi.MacOS.Link;

namespace Thermi.MacOS.Tests;

/// <summary>The link between thermi's overlay and its window, as each end reads the other and knows which is the window.</summary>
public sealed class LinkTests
{
    // An end of another version, as across an update's swap, writes a kind of frame this one does not know: it is passed by
    // its length, and the link reads on.
    [Fact(Timeout = Bound.Test)]
    public async Task AnEndPassesAFrameOfAKindItDoesNotKnow()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("thermi-link-");
        try
        {
            var path = Path.Combine(folder.FullName, "l.sock");
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(1);
            using var writer = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await writer.ConnectAsync(new UnixDomainSocketEndPoint(path), cancel);
            using var accepted = await listener.AcceptAsync(cancel);
            using var reader = new LinkConnection(accepted);
            using var newer = new LinkConnection(writer);

            newer.WriteNow(new LinkFrame((LinkKind)200, false, [1, 2, 3]));
            newer.WriteNow(LinkFrame.Hotkeys(42));
            var read = await reader.ReadAsync(cancel);

            Assert.Equal(42L, read?.Status);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // The window's connection said hello, and another after it, as a second window; each that ends after is no more the
    // window. The hotkeys are taken again each time a window is no more: here, as the second took the first's place, and as
    // it left. The first leaving after changes nothing.
    [Fact]
    public void AWindowThatIsNoMoreTakesTheHotkeysAgain()
    {
        var wakes = 0;
        var held = new WindowHeld<object>(() => wakes++);
        var first = new object();
        var second = new object();

        object?[] replaced = [held.Hello(first), held.Hello(second)];
        bool[] left = [held.Left(first), held.Left(second)];

        Assert.Equal([null, first], replaced);
        Assert.Equal([false, true], left);
        Assert.Equal(2, wakes);
        Assert.Null(held.Window);
    }
}

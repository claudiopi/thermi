using Thermi.Core.Fans;
using Thermi.Core.Pipe;

namespace Thermi.Tests.Fans;

/// <summary>
/// The service's fans door as a client's connection reaches it: each message the client writes is answered by Core's door,
/// as the service's pipe or socket answers it, with <paramref name="fans"/>, and the answer waits to be read.
/// </summary>
internal sealed class RigDoor(FanView fans, bool readsOnly, List<FanMessage> taken, TimeProvider time) : Stream
{
    private readonly MemoryStream _written = new();
    private readonly MemoryStream _answers = new();

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <summary>
    /// What a client asking <paramref name="message"/> gets from a door that answers <paramref name="fans"/>, taking the
    /// messages it reads into <paramref name="taken"/>, and judging the caller a network logon with <paramref name="readsOnly"/>;
    /// none where no door answers.
    /// </summary>
    public static async Task<FanDoorAnswer?> AskAsync(
        FanView? fans, bool readsOnly, List<FanMessage> taken, TimeProvider time, FanMessage message, CancellationToken stop)
    {
        if (fans is null)
        {
            return null;
        }

        await using var door = new RigDoor(fans, readsOnly, taken, time);
        return await FanDoor.AskAsync(door, message, stop);
    }

    public override void Write(byte[] buffer, int offset, int count) => _written.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _written.Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    // What was written is read by the door, which writes its answers after it.
    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        using var connection = new MemoryStream();
        _written.Position = 0;
        await _written.CopyToAsync(connection, cancellationToken);
        _written.SetLength(0);
        var sent = (int)connection.Length;
        connection.Position = 0;
        await FanDoor.AnswerAsync(
            connection,
            readsOnly,
            message =>
            {
                taken.Add(message);
                return fans;
            },
            time,
            cancellationToken);
        _answers.Write(connection.ToArray().AsSpan(sent));
        _answers.Position -= connection.Length - sent;
    }

    public override void Flush() => throw new NotSupportedException("Only flushed asynchronously.");

    public override int Read(byte[] buffer, int offset, int count) => _answers.Read(buffer, offset, count);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(_answers.Read(buffer.Span));

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _written.Dispose();
            _answers.Dispose();
        }

        base.Dispose(disposing);
    }
}

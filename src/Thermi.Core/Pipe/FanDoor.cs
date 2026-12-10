using System.Text;
using System.Text.Json;

using Thermi.Core.Fans;

namespace Thermi.Core.Pipe;

/// <summary>
/// One connection of the fans' door, Windows' pipe and Linux's socket alike
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md): one JSON message a line, at most
/// <see cref="FanMessage.MaxBytes"/> and <see cref="PerSecond"/> a second, each parsed by <see cref="FanMessage"/> as
/// untrusted input and answered with a line, every fan as it stands after it, or why it changed nothing. A line past the
/// cap is answered and ends the connection, as what follows it cannot be told from it.
/// </summary>
public static class FanDoor
{
    public const int PerSecond = 10;

    /// <summary>Windows' pipe of the fans' door.</summary>
    public const string PipeName = "thermi-fans";

    /// <summary>Linux's socket of the fans' door, beside the sensors' in the folder the socket unit makes.</summary>
    public const string SocketPath = "/run/thermi/fans.sock";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>Answers each line of <paramref name="connection"/> until the client leaves; <paramref name="remote"/> for a caller who only reads.</summary>
    public static Task AnswerAsync(Stream connection, bool remote, Func<FanMessage, FanView> answer, TimeProvider time, CancellationToken stop) =>
        AnswerAsync(connection, _ => Task.FromResult(remote), null, answer, time, stop);

    /// <summary>
    /// Answers each line of <paramref name="connection"/> until the client leaves, or sends nothing for <paramref name="idle"/>;
    /// <paramref name="remote"/> is asked only once a message would change something, and once for the connection.
    /// </summary>
    public static async Task AnswerAsync(
        Stream connection,
        Func<CancellationToken, Task<bool>> remote,
        TimeSpan? idle,
        Func<FanMessage, FanView> answer,
        TimeProvider time,
        CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(time);
        var window = time.GetTimestamp();
        var read = 0;
        var buffered = new Buffered();
        bool? reads = null;
        while (await LineAsync(connection, buffered, idle, time, stop) is { } line)
        {
            if (++read > PerSecond)
            {
                var left = Second - time.GetElapsedTime(window);
                if (left > TimeSpan.Zero)
                {
                    await Task.Delay(left, time, stop);
                }

                (window, read) = (time.GetTimestamp(), 1);
            }

            var parsed = line.Length > FanMessage.MaxBytes
                ? new FanMessageRead(null, FanMessageRefusal.TooLarge)
                : FanMessage.Parse(line);
            if (parsed.Message is { Kind: not FanMessageKind.Read } && (reads ??= await remote(stop)))
            {
                parsed = new FanMessageRead(null, FanMessageRefusal.ReadsOnly);
            }

            var answered = parsed.Message is { } message ? answer(message).Write() : Refused(parsed.Refused!.Value);
            await connection.WriteAsync(Encoding.UTF8.GetBytes(answered + "\n"), stop);
            if (parsed.Refused == FanMessageRefusal.TooLarge)
            {
                return;
            }
        }
    }

    /// <summary>The answer to a message that changed nothing.</summary>
    public static string Refused(FanMessageRefusal refusal) =>
        $"{{\"refused\":\"{JsonNamingPolicy.CamelCase.ConvertName(refusal.ToString())}\"}}";

    // One line, or past the cap the bytes read so far, which the parser refuses unread; null once the client left, or sent
    // nothing for the idle time. What came after a line waits in the buffer for the next.
    private static async Task<byte[]?> LineAsync(Stream connection, Buffered buffered, TimeSpan? idle, TimeProvider time, CancellationToken stop)
    {
        if (idle is not { } wait)
        {
            return await LineAsync(connection, buffered, stop);
        }

        using var quiet = new CancellationTokenSource(wait, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, quiet.Token);
        try
        {
            return await LineAsync(connection, buffered, linked.Token);
        }
        catch (OperationCanceledException) when (quiet.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task<byte[]?> LineAsync(Stream connection, Buffered buffered, CancellationToken stop)
    {
        var line = new List<byte>();
        while (line.Count <= FanMessage.MaxBytes)
        {
            if (buffered.Start == buffered.End)
            {
                (buffered.Start, buffered.End) = (0, await connection.ReadAsync(buffered.Bytes, stop));
                if (buffered.End == 0)
                {
                    return null;
                }
            }

            var end = Array.IndexOf(buffered.Bytes, (byte)'\n', buffered.Start, buffered.End - buffered.Start);
            line.AddRange(buffered.Bytes.AsSpan(buffered.Start, (end < 0 ? buffered.End : end) - buffered.Start));
            buffered.Start = end < 0 ? buffered.End : end + 1;
            if (end >= 0)
            {
                return [.. line];
            }
        }

        return [.. line];
    }

    private sealed class Buffered
    {
        public byte[] Bytes { get; } = new byte[4096];

        public int Start { get; set; }

        public int End { get; set; }
    }
}

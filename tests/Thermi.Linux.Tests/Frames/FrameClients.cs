namespace Thermi.Linux.Tests.Frames;

/// <summary>
/// Programs on the frames' socket that are no layer, in Python: a server that holds the socket's name, and clients that
/// send what a layer never does. Each says what came of it on its last line.
/// </summary>
internal static class FrameClients
{
    /// <summary>
    /// A server on an abstract name: with <c>read</c>, it takes in every connection and counts what it receives, as a
    /// squatter would; with <c>hold</c>, it takes them in and reads nothing, as a stalled service. It says it listens, and
    /// after the seconds it is given what it received.
    /// </summary>
    public const string Listener = """
        import select, socket, sys, time
        server = socket.socket(socket.AF_UNIX, socket.SOCK_SEQPACKET)
        server.bind('\0' + sys.argv[1])
        server.listen(64)
        print('listening', flush=True)
        reads = sys.argv[2] == 'read'
        held, received, end = [], 0, time.monotonic() + float(sys.argv[3])
        while time.monotonic() < end:
            ready, _, _ = select.select([server] + (held if reads else []), [], [], 0.1)
            for each in ready:
                if each is server:
                    held.append(server.accept()[0])
                else:
                    data = each.recv(8192)
                    received += len(data)
                    if not data:
                        held.remove(each)
        print(f'received {received}' if reads else 'held', flush=True)
        """;

    /// <summary>
    /// The clients of <see cref="FramesTests.Client"/>, by name, started once the service tells the game's rate: each says
    /// its process id, then does what its row says and tells, on its last line, whether the service dropped it.
    /// </summary>
    public const string Clients = """
        import os, socket, struct, sys, time
        name, mode = sys.argv[1], sys.argv[2]

        def connect():
            client = socket.socket(socket.AF_UNIX, socket.SOCK_SEQPACKET)
            client.connect('\0' + name)
            return client

        # The service may drop a connection at any time before a send, as it refuses a seat or its process ends: a send
        # to it fails, which says so as the connection's end does.
        def sent(client, data):
            try:
                client.send(data)
                return True
            except (BrokenPipeError, ConnectionResetError):
                return False

        def now():
            return time.clock_gettime_ns(time.CLOCK_MONOTONIC)

        def message(times):
            return struct.pack('<IHH', 0x52464854, 1, len(times)) + b''.join(struct.pack('<Q', at) for at in times)

        # The service never writes, so a connection that ends was dropped, and one still open after the wait was kept.
        def dropped(client, wait=3):
            client.settimeout(wait)
            try:
                return client.recv(1) == b''
            except socket.timeout:
                return False
            except OSError:
                return True

        print(f'pid {os.getpid()}', flush=True)
        if mode == 'Garbage':
            client, silent, since = connect(), connect(), time.monotonic()
            said = 'dropped' if not sent(client, b'hello') or dropped(client) else 'kept'
            gone, held = dropped(silent, 8), time.monotonic() - since
            # Dropped for its silence, the service's 5 s, and not refused a seat as it came.
            print(said, 'kept' if not gone else 'dropped' if held >= 4 else f'dropped after {held:.1f} s')
        elif mode == 'Ahead':
            client = connect()
            print('dropped' if not sent(client, message([now() + 10_000_000_000])) or dropped(client) else 'kept')
        elif mode == 'Flood':
            client = connect()
            client.setblocking(False)
            end, kept = time.monotonic() + 8, True
            while kept and time.monotonic() < end:
                try:
                    kept = sent(client, message([now()] * 512))
                except BlockingIOError:
                    time.sleep(0.001)
            print('flooded' if kept else 'dropped')
        elif mode == 'Crowd':
            crowd = [connect() for _ in range(10)]
            # The service refuses a seat past the second's as it takes the connection in, before the client sends.
            time.sleep(0.5)
            print(f'kept {sum(1 for client in crowd if sent(client, message([now()])) and not dropped(client, 1))}')
        elif mode == 'Passed':
            client, parent = connect(), os.getpid()
            if os.fork() > 0:
                os._exit(0)
            # A pidfd tells its process gone only once it is reaped, as its id then leaves /proc.
            end = time.monotonic() + 10
            while os.path.exists(f'/proc/{parent}') and time.monotonic() < end:
                time.sleep(0.05)
            if os.path.exists(f'/proc/{parent}'):
                print(f'parent {parent} not reaped in 10 s', flush=True)
            else:
                print('dropped' if not sent(client, message([now()])) or dropped(client) else 'kept', flush=True)
        """;

    /// <summary>What each client says as it ends, as the requirement has the service answer it.</summary>
    public static string Expected(FramesTests.Client client) => client switch
    {
        FramesTests.Client.Flood => "flooded",
        FramesTests.Client.Crowd => $"kept {Thermi.Sensors.Linux.Frames.FramesSocket.NewPerSecond}",
        FramesTests.Client.Garbage => "dropped dropped",
        FramesTests.Client.Ahead or FramesTests.Client.Passed => "dropped",
        _ => throw new ArgumentOutOfRangeException(nameof(client)),
    };
}

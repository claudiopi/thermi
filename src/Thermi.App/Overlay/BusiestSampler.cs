using Thermi.Core.Tray;

namespace Thermi.App.Overlay;

/// <summary>
/// What a critical CPU or GPU value's tooltip names as busiest, read only while one is critical, so it costs nothing
/// otherwise: every other second, off the host's loop, whose paints a read would hold up, each read spanning the 2 s since
/// the last. The OS's own reader says what was busiest between two reads.
/// </summary>
internal sealed class BusiestSampler(Func<IBusiestReader> open, Action<Busiest>? found = null) : IDisposable
{
    private readonly Lock _gate = new();
    private IBusiestReader? _reader;
    private bool _wanted;
    private int _samples;
    private Task _reading = Task.CompletedTask;
    private volatile Busiest? _busiest;

    /// <summary>The busiest process on the CPU and on the GPU, each over the last 2 s; null while not read.</summary>
    public Busiest? Now => _busiest;

    /// <summary>
    /// Called once a second: while <paramref name="wanted"/>, the reader reads every other call, and finds the busiest once
    /// two reads make a rate; else it is let go, with what it read.
    /// </summary>
    public void Sample(bool wanted)
    {
        if (!wanted)
        {
            Dispose();
            return;
        }

        lock (_gate)
        {
            _wanted = true;
        }

        if (++_samples % 2 == 1 && _reading.IsCompleted)
        {
            _reading = Task.Run(Read);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _wanted = false;
            _reader?.Dispose();
            _reader = null;
            _busiest = null;
        }

        _samples = 0;
    }

    private void Read()
    {
        Busiest? read;
        lock (_gate)
        {
            if (!_wanted)
            {
                return;
            }

            _reader ??= open();
            read = _reader.Read();
            _busiest = read ?? _busiest;
        }

        if (read is not null)
        {
            found?.Invoke(read);
        }
    }
}

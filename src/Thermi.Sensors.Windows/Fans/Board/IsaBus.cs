using System.Security.AccessControl;
using System.Security.Principal;

namespace Thermi.Sensors.Windows.Fans.Board;

/// <summary>
/// LibreHardwareMonitor's mutex of the board's bus, which every program that reads the board's chip takes: the fans' thread
/// takes it itself, waiting up to <see cref="Wait"/>, before each write, as the library's own wait of 10 ms would skip the
/// write silently while another program reads (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
/// The library's write then takes it again on the same thread, which a mutex allows.
/// </summary>
internal sealed class IsaBus : IDisposable
{
    /// <summary>The name LibreHardwareMonitor gives it, and the board's other programs.</summary>
    public const string Name = @"Global\Access_ISABUS.HTP.Method";

    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private readonly Mutex _mutex;

    /// <summary>Opens the mutex, or makes it open to everyone as the library does, so the board's other programs still take it.</summary>
    public IsaBus(string name = Name)
    {
        var security = new MutexSecurity();
        security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), MutexRights.FullControl, AccessControlType.Allow));
        _mutex = MutexAcl.Create(false, name, out _, security);
    }

    /// <summary>Takes the bus, or false when another holds it past <see cref="Wait"/>. One left abandoned by a process that ended is taken.</summary>
    public bool Take()
    {
        try
        {
            return _mutex.WaitOne(Wait);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    public void Release() => _mutex.ReleaseMutex();

    public void Dispose() => _mutex.Dispose();
}

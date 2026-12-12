using System.ComponentModel;
using System.ServiceProcess;
using Thermi.Core.Fans;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Services;

namespace Thermi.Windows.Commands;

/// <summary>The known fan programs' services, which "Stop" stops for thermi and "Give back" starts again; tests replace it.</summary>
internal interface IFanServices
{
    /// <summary>Each known fan program's service that runs, with how it starts, as Windows names its start types.</summary>
    IReadOnlyList<(string Name, string Start)> Running();

    /// <summary>Has the service start as <paramref name="start"/> says, a start type as <see cref="Running"/> names it.</summary>
    void Starts(string name, string start);

    /// <summary>Stops the service and waits until it stopped; false when it did not, or another running service depends on it.</summary>
    bool Stop(string name);

    /// <summary>Starts the service, where it stopped.</summary>
    void Start(string name);

    /// <summary>Whether Windows still has the service.</summary>
    bool Exists(string name);
}

/// <summary>
/// Windows' own, by the service control manager: the elevated mode runs as SYSTEM, which may change any service, so each
/// is matched by its service name alone, the name <see cref="FanSwitch.TakenOf"/> takes back, and none stops what depends on it.
/// </summary>
internal sealed class WindowsFanServices : IFanServices
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    public IReadOnlyList<(string Name, string Start)> Running()
    {
        var running = new List<(string Name, string Start)>();
        foreach (var service in ServiceController.GetServices())
        {
            using (service)
            {
                if (service.Status != ServiceControllerStatus.Stopped && FanRules.IsFanProgram(service.ServiceName))
                {
                    running.Add((service.ServiceName, service.StartType.ToString()));
                }
            }
        }

        return running;
    }

    // The raw call, since the tag must be null: the friendly overload of ChangeServiceConfig always passes one.
    public unsafe void Starts(string name, string start)
    {
        if (!Enum.TryParse<ServiceStartMode>(start, out var mode)
            || mode is not (ServiceStartMode.Automatic or ServiceStartMode.Manual or ServiceStartMode.Disabled))
        {
            return;
        }

        var manager = PInvoke.OpenSCManager((PCWSTR)null, (PCWSTR)null, PInvoke.SC_MANAGER_CONNECT);
        var service = SC_HANDLE.Null;
        try
        {
            fixed (char* serviceName = name)
            {
                service = manager.IsNull ? SC_HANDLE.Null : PInvoke.OpenService(manager, serviceName, PInvoke.SERVICE_CHANGE_CONFIG);
                if (service.IsNull || !PInvoke.ChangeServiceConfig(
                    service, (ENUM_SERVICE_TYPE)PInvoke.SERVICE_NO_CHANGE, (SERVICE_START_TYPE)(uint)mode,
                    (SERVICE_ERROR)PInvoke.SERVICE_NO_CHANGE, null, null, null, null, null, null, null))
                {
                    throw new Win32Exception();
                }
            }
        }
        finally
        {
            Close(service);
            Close(manager);
        }
    }

    public bool Stop(string name)
    {
        using var service = new ServiceController(name);
        try
        {
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                service.Stop(stopDependentServices: false);
                service.WaitForStatus(ServiceControllerStatus.Stopped, Wait);
            }

            return true;
        }
        catch (Exception ex) when (ex is System.ServiceProcess.TimeoutException or InvalidOperationException)
        {
            return false;
        }
    }

    public void Start(string name)
    {
        using var service = new ServiceController(name);
        if (service.Status == ServiceControllerStatus.Stopped)
        {
            service.Start();
        }
    }

    public bool Exists(string name)
    {
        using var service = new ServiceController(name);
        try
        {
            _ = service.Status;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static void Close(SC_HANDLE handle)
    {
        if (!handle.IsNull)
        {
            PInvoke.CloseServiceHandle(handle);
        }
    }
}

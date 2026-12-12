using System.ServiceProcess;
using Thermi.Core.Fans;
using Thermi.Sensors.Windows.Frames;

namespace Thermi.Sensors.Windows.Fans.Host;

/// <summary>
/// The known fan programs running, as processes or as services, each by its name, which the fan rules match: while one
/// runs, every fan is given back to it, never fought over. A service by its service name, as the elevated mode's "Stop"
/// stops it.
/// </summary>
internal static class FanPrograms
{
    public static IReadOnlyCollection<string> Running()
    {
        var running = new List<string>();
        running.AddRange(ProcessList.Names().Where(FanRules.IsFanProgram));
        foreach (var service in ServiceController.GetServices())
        {
            using (service)
            {
                if (service.Status != ServiceControllerStatus.Stopped && FanRules.IsFanProgram(service.ServiceName))
                {
                    running.Add(service.ServiceName);
                }
            }
        }

        return running;
    }
}

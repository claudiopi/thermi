using Thermi.Core.Translations;

namespace Thermi.Core.Processes;

/// <summary>The OS's own monitor of its processes, which the busiest page's button opens, named as its OS names it.</summary>
[Translated]
public enum SystemMonitor
{
    /// <summary>Windows' Task Manager.</summary>
    TaskManager,

    /// <summary>A Mac's Activity Monitor.</summary>
    ActivityMonitor,

    /// <summary>The system monitor a Linux desktop ships, as GNOME's or KDE Plasma's.</summary>
    SystemMonitor,
}

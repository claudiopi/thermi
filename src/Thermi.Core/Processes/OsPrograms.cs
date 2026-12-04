using Thermi.Core.Bridge;

namespace Thermi.Core.Processes;

/// <summary>Why a program's processes are not offered to end.</summary>
public enum KeptFromEnd
{
    /// <summary>The OS needs it: its end would stop the PC, end the session or leave the desktop without its shell.</summary>
    OsNeeds,

    /// <summary>thermi's own, which "Exit thermi" ends.</summary>
    Thermi,

    /// <summary>Another user's or an administrator's, none of which the person may end.</summary>
    NotYours,
}

/// <summary>The programs, by the name <see cref="BusyPrograms.ProgramOf"/> gives, that are never ended on each OS.</summary>
public static class OsPrograms
{
    private static readonly HashSet<string> Thermis = new(StringComparer.OrdinalIgnoreCase)
    {
        "thermi", "thermi-cli", "thermi-sensors", "thermi-elevated",
    };

    // Windows' kernel and session: what Task Manager warns ends Windows or signs out, its shell, and its text input.
    private static readonly HashSet<string> Windows = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Secure System", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "LsaIso", "svchost", "dwm", "fontdrvhost", "sihost", "explorer", "ctfmon",
    };

    // Linux's init, the user's manager and bus, and each desktop's shell, compositor and session manager.
    private static readonly HashSet<string> Linux = new(StringComparer.Ordinal)
    {
        "systemd", "init", "dbus-daemon", "dbus-broker", "dbus-broker-launch", "gnome-shell", "gnome-session-binary",
        "gnome-session-service", "kwin_wayland", "kwin_x11", "plasmashell", "ksmserver", "sway", "Hyprland", "Xwayland", "Xorg",
        "gdm", "sddm", "lightdm",
    };

    // A Mac's kernel, launchd, the window server and the session, whose end signs the person out.
    private static readonly HashSet<string> MacOS = new(StringComparer.OrdinalIgnoreCase)
    {
        "kernel_task", "launchd", "WindowServer", "loginwindow",
    };

    /// <summary>Why the program named <paramref name="program"/> is never ended on <paramref name="os"/>, or null.</summary>
    public static KeptFromEnd? Kept(string program, HostOs os) =>
        Thermis.Contains(program) ? KeptFromEnd.Thermi
        : Needed(os).Contains(program) ? KeptFromEnd.OsNeeds
        : null;

    private static HashSet<string> Needed(HostOs os) => os switch
    {
        HostOs.Windows => Windows,
        HostOs.Linux => Linux,
        HostOs.MacOS => MacOS,
        _ => [],
    };
}

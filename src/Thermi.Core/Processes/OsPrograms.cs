using Thermi.Core.Bridge;
using Thermi.Core.Translations;

namespace Thermi.Core.Processes;

/// <summary>Why a row's processes are not offered to end, which the page says beside its grayed End.</summary>
[Translated]
public enum KeptFromEnd
{
    /// <summary>The OS needs it: its end would stop the PC, end the session, unlock it, or leave the desktop without its shell.</summary>
    OsNeeds,

    /// <summary>thermi's own, which "Exit thermi" ends.</summary>
    Thermi,

    /// <summary>Another user's or an administrator's, which the person may not end.</summary>
    NotYours,

    /// <summary>thermi runs as administrator or root, and could end what the person cannot.</summary>
    Raised,

    /// <summary>A Mac's service of Apple's that runs for one app alone and ends with it, as the pages of an app's web view.</summary>
    ServesAnApp,
}

/// <summary>
/// The programs, by the name <see cref="BusyPrograms.ProgramOf"/> gives, that are never ended on each OS, and those whose
/// processes each run something else, as a shell's, which are never counted as one program.
/// </summary>
public static class OsPrograms
{
    // Linux cuts a process's own name to 15 characters, which is all thermi reads of another user's.
    private const int LinuxNameLength = 15;

    private static readonly HashSet<string> Thermis = new(StringComparer.OrdinalIgnoreCase)
    {
        "thermi", "thermi-cli", "thermi-sensors", "thermi-elevated",
    };

    // Whatever a person uses to read or see the screen, on any OS.
    private static readonly HashSet<string> Assistive = new(StringComparer.OrdinalIgnoreCase)
    {
        "Narrator", "Magnify", "nvda", "orca", "VoiceOver",
    };

    // Windows' kernel and session: what Task Manager warns ends Windows or signs out, its shell, and its text input.
    private static readonly HashSet<string> Windows = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Registry", "Secure System", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
        "LsaIso", "svchost", "dwm", "fontdrvhost", "sihost", "explorer", "ctfmon", "TextInputHost", "LogonUI", "LockApp",
    };

    // Linux's init, the user's manager, bus, sound, portals and keyring, and each desktop's shell, compositor, window
    // manager, session leader and screen locker, whose end leaves the person without a desktop or unlocks it.
    private static readonly HashSet<string> Linux = new(StringComparer.Ordinal)
    {
        "systemd", "init", "dbus-daemon", "dbus-broker", "dbus-broker-launch", "pipewire", "pipewire-pulse", "wireplumber",
        "xdg-desktop-portal", "xdg-document-portal", "xdg-permission-store", "xdg-desktop-portal-gnome", "xdg-desktop-portal-gtk",
        "xdg-desktop-portal-kde", "xdg-desktop-portal-wlr", "xdg-desktop-portal-hyprland", "gnome-keyring-daemon", "kwalletd5", "kwalletd6",
        "at-spi-bus-launcher",
        "at-spi2-registryd", "polkitd", "gvfsd", "gvfsd-fuse", "gdm", "gdm3", "gdm-wayland-session", "gdm-x-session", "sddm",
        "lightdm", "gnome-shell", "gnome-session-binary", "gnome-session-service", "gnome-session-ctl", "kwin_wayland", "kwin_x11",
        "plasmashell", "ksmserver", "plasma_session", "startplasma-wayland", "startplasma-x11", "xfce4-session", "xfwm4",
        "cinnamon-session", "cinnamon", "mate-session", "marco", "mutter", "sway", "Hyprland", "labwc", "wayfire", "river", "niri",
        "weston", "i3", "Xwayland", "Xorg", "swaylock", "hyprlock", "i3lock", "xscreensaver", "light-locker", "xsecurelock",
        "kscreenlocker_greet", "xfce4-screensaver", "cinnamon-screensaver", "mate-screensaver",
    };

    // A Mac's own, wherever their path is not read.
    private static readonly HashSet<string> MacOS = new(StringComparer.OrdinalIgnoreCase)
    {
        "launchd", "WindowServer", "loginwindow",
    };

    // Where a Mac's system keeps the daemons, agents and services it runs on. The apps and tools Apple ships for the person,
    // under /System/Applications, /bin and /usr/bin, as Terminal and its shell, are theirs to end, as Force Quit does.
    private static readonly string[] Apple =
    [
        "/System/Library/", "/System/Volumes/Preboot/Cryptexes/OS/", "/Library/Apple/", "/sbin/", "/usr/sbin/", "/usr/libexec/",
        "/usr/lib/", "/private/var/db/",
    ];

    // launchd starts each for the app that asks, under no parent of the app's, so the app's row cannot hold it.
    private const string XpcServices = "/XPCServices/";

    // Shells and interpreters, each of whose processes runs a script of its own.
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "dash", "zsh", "fish", "ksh", "tcsh", "csh", "nu", "pwsh", "powershell", "cmd",
        "node", "deno", "bun", "java", "javaw", "dotnet", "ruby", "perl", "php", "lua", "Rscript", "wscript", "cscript", "osascript",
    };

    // What serves the app that started it, shared by many apps: its web pages, or a console's window; on Linux WebKitGTK's
    // pages, and the bubblewrap sandbox WebKit starts them in. Each of its processes counts as that app.
    private static readonly HashSet<string> Runtimes = new(StringComparer.OrdinalIgnoreCase)
    {
        "msedgewebview2", "CefSharp.BrowserSubprocess", "conhost", "OpenConsole",
        "WebKitWebProcess", "WebKitNetworkProcess", "WebKitGPUProcess", "bwrap",
    };

    /// <summary>Whether <paramref name="program"/> serves the app that started it, whose program its processes count as.</summary>
    public static bool IsRuntime(string program) => Runtimes.Contains(program);

    /// <summary>Why <paramref name="process"/>, of the program <paramref name="program"/>, is never ended on <paramref name="os"/>, or null.</summary>
    public static KeptFromEnd? Kept(ListedProcess process, string program, HostOs os) =>
        Thermis.Contains(program) ? KeptFromEnd.Thermi
        : os == HostOs.MacOS && IsApples(process.Path) && process.Path!.Contains(XpcServices, StringComparison.Ordinal) ? KeptFromEnd.ServesAnApp
        : HoldsTheSession(program, os) || Needed(process, program, os) ? KeptFromEnd.OsNeeds
        : null;

    /// <summary>
    /// Whether <paramref name="program"/> is one of what <paramref name="os"/>'s session runs on, by its name, as its
    /// shell, compositor or screen reader, whose ancestors no end reaches: on a Mac not each program of the system's, as a
    /// terminal's shell.
    /// </summary>
    public static bool HoldsTheSession(string program, HostOs os) => Assistive.Contains(program) || os switch
    {
        HostOs.Windows => Windows.Contains(program),
        HostOs.Linux => Linux.Contains(program),
        HostOs.MacOS => MacOS.Contains(program),
        _ => false,
    };

    /// <summary>Whether <paramref name="program"/> is a shell's or an interpreter's, whose processes are rows of their own.</summary>
    public static bool IsHost(string program) =>
        Hosts.Contains(program) || program.StartsWith("python", StringComparison.OrdinalIgnoreCase);

    // Beyond what the session runs on by name: Linux's process 1, kernel threads and names cut short of what the session
    // runs on, and a Mac's programs of Apple's.
    private static bool Needed(ListedProcess process, string program, HostOs os) => os switch
    {
        HostOs.Linux => LinuxNeeded(process, program),
        HostOs.MacOS => IsApples(process.Path),
        HostOs.Windows => false,
        _ => false,
    };

    private static bool IsApples(string? path) =>
        path is not null && Array.Exists(Apple, folder => path.StartsWith(folder, StringComparison.Ordinal));

    // Process 1, and the kernel's threads, which kthreadd, process 2, starts; a name another user's process gives in full
    // only up to Linux's cut.
    private static bool LinuxNeeded(ListedProcess process, string program) =>
        process.Id is 1 or 2 || process.Parent == 2
        || (process.Path is null && program.Length == LinuxNameLength
            && Linux.Any(name => name.Length > LinuxNameLength && name.StartsWith(program, StringComparison.Ordinal)));
}

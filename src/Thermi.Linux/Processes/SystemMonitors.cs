namespace Thermi.Linux.Processes;

/// <summary>The system monitor the person's desktop ships.</summary>
internal static class SystemMonitors
{
    // Each desktop's, by the name XDG_CURRENT_DESKTOP gives the desktop; on another, as Cinnamon or a session started by
    // hand, the first of them found, the newer GNOME apps' last.
    private static readonly (string Desktop, string Program)[] Known =
    [
        ("GNOME", "gnome-system-monitor"),
        ("KDE", "plasma-systemmonitor"),
        ("XFCE", "xfce4-taskmanager"),
        ("MATE", "mate-system-monitor"),
        ("", "resources"),
    ];

    /// <summary>The program of the desktop's system monitor, or null where none is installed.</summary>
    public static string? Find() =>
        Find(Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"), program => GLib.Functions.FindProgramInPath(program) is not null);

    /// <summary>The system monitor of <paramref name="desktop"/>, as XDG_CURRENT_DESKTOP names it, among those installed.</summary>
    public static string? Find(string? desktop, Func<string, bool> installed)
    {
        var desktops = (desktop ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
        var own = Known.Where(each => desktops.Contains(each.Desktop, StringComparer.OrdinalIgnoreCase));
        return own.Concat(Known).Select(each => each.Program).FirstOrDefault(installed);
    }

    /// <summary>
    /// Starts <paramref name="program"/> as the person, through GIO with the display's launch context, which hands it the
    /// desktop's token for the window's click, so it comes in front.
    /// </summary>
    public static void Open(string program)
    {
        using var app = Gio.AppInfoHelper.CreateFromCommandline(program, null, Gio.AppInfoCreateFlags.None);
        using var context = Gdk.Display.GetDefault()?.GetAppLaunchContext();
        _ = app.Launch(null, context);
    }
}

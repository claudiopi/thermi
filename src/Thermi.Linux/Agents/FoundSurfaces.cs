using System.Text;
using Thermi.Linux.Desktop;

namespace Thermi.Linux.Agents;

/// <summary>
/// The surfaces the overlay last found on this session's display, which <c>thermi-cli</c> reads where no overlay runs to
/// ask: one that found none, as on Weston, ended at once, and the desktop cannot show it. Kept in the session's runtime
/// folder, which ends with the session, and only for the display it was found on.
/// </summary>
internal static class FoundSurfaces
{
    /// <summary>Records <paramref name="kind"/> for this session's display; nothing where the session has no runtime folder.</summary>
    public static void Write(SurfaceKind kind)
    {
        try
        {
            using var said = new MemoryStream(Encoding.UTF8.GetBytes($"{kind} {Display()}"));
            RuntimeFolder.Write(Name, said);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without it, thermi-cli answers as it did before any overlay ran here.
        }
    }

    /// <summary>What the overlay found on this display, or null where none recorded it.</summary>
    public static SurfaceKind? Read()
    {
        try
        {
            var said = File() is { } file && System.IO.File.Exists(file) ? System.IO.File.ReadAllText(file).Split(' ', 2) : [];
            return said.Length == 2 && said[1] == Display() && Enum.TryParse<SurfaceKind>(said[0], out var kind) ? kind : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private const string Name = "surfaces";

    private static string? File() => RuntimeFolder.File(Name);

    private static string Display() =>
        $"{Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")}/{Environment.GetEnvironmentVariable("DISPLAY")}";
}

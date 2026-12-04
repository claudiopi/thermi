using Thermi.App.Processes;
using Thermi.Core.Processes;
using Thermi.MacOS.Painting;

namespace Thermi.MacOS.Processes;

/// <summary>
/// What a program shows of itself on a Mac, as the Finder and the Dock show it: the icon and the name of the outermost app
/// that holds it, as an app's helpers count as the app, or else its own file's icon and the name its running app gives.
/// On AppKit's main thread, where the bridge asks.
/// </summary>
internal static class ProgramFiles
{
    private const int IconSize = 64;

    public static ProgramFile? Of(ListedProcess process)
    {
        if (process.Path is not { } path)
        {
            return null;
        }

        var app = path.IndexOf(".app/", StringComparison.OrdinalIgnoreCase) is var end and >= 0 ? path[..(end + ".app".Length)] : null;
        var title = app is not null ? NSFileManager.DefaultManager.DisplayName(app) : Running(process.Id);
        return new ProgramFile(IconOf(app ?? path), title);
    }

    private static string? Running(int id)
    {
        using var app = NSRunningApplication.GetRunningApplication(id);
        return app?.LocalizedName;
    }

    // The icon at 64 pixels, so it stays sharp on a scaled screen, drawn upright on a picture whose y grows downward.
    private static byte[]? IconOf(string path)
    {
        using var icon = NSWorkspace.SharedWorkspace.IconForFile(path);
        var size = new CGRect(0, 0, IconSize, IconSize);
        using var image = icon.AsCGImage(ref size, null, null);
        if (image is null)
        {
            return null;
        }

        using var picture = new Picture(IconSize, IconSize, Picture.Srgb);
        picture.Context.SaveState();
        picture.Context.TranslateCTM(0, IconSize);
        picture.Context.ScaleCTM(1, -1);
        picture.Context.DrawImage(new CGRect(0, 0, IconSize, IconSize), image);
        picture.Context.RestoreState();
        return picture.Png();
    }
}

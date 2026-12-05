using Thermi.App.Processes;
using Thermi.Core.Processes;
using Thermi.Linux.Painting;

namespace Thermi.Linux.Processes;

/// <summary>
/// Programs' titles and icons as the desktop's launcher shows them: the desktop entry, in the XDG data folders' and Flatpak's
/// and Snap's exported <c>applications</c>, whose command, <c>TryExec</c>, <c>StartupWMClass</c> or id names the program,
/// or else whose command lies in the program's own folder, as a browser's launcher script beside it; its <c>Name</c> in
/// the person's language, and its <c>Icon</c> drawn by the desktop's icon theme. The entries are read once, as the first
/// program is asked of; GTK's, so on its main loop.
/// </summary>
internal sealed class ProgramEntries
{
    private const string Group = "Desktop Entry";
    private const int IconSize = 64;

    // Folders of many programs, where a launcher beside a program says nothing of it.
    private static readonly HashSet<string> Shared = new(StringComparer.Ordinal)
    {
        "/usr/bin", "/bin", "/usr/sbin", "/sbin", "/usr/local/bin", "/usr/games", "/snap/bin", "/usr/libexec", "/usr/lib",
    };

    private (Dictionary<string, Entry> ByName, Dictionary<string, Entry> ByFolder)? _entries;

    public ProgramFile? FileOf(string program, string? path)
    {
        var (byName, byFolder) = _entries ??= Read();
        var folder = path is null ? null : Path.GetDirectoryName(path);
        var entry = byName.GetValueOrDefault(program) ?? (folder is null ? null : byFolder.GetValueOrDefault(folder));
        return entry is null ? null : new ProgramFile(IconOf(entry.Icon), entry.Name);
    }

    // The person's entries first, then the system's by XDG's order, the ones a launcher shows before those it hides: the
    // first to name a program is its.
    private static (Dictionary<string, Entry>, Dictionary<string, Entry>) Read()
    {
        var byName = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var byFolder = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var entry in Folders().SelectMany(Files).Select(Parsed).OfType<Entry>().OrderBy(entry => entry.Unlisted))
        {
            foreach (var name in entry.Names)
            {
                byName.TryAdd(name, entry);
            }

            if (entry.Folder is { } folder && !Shared.Contains(folder))
            {
                byFolder.TryAdd(folder, entry);
            }
        }

        return (byName, byFolder);
    }

    private static IEnumerable<string> Folders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] exports = [Path.Combine(home, ".local/share/flatpak/exports/share"), "/var/lib/flatpak/exports/share", "/var/lib/snapd/desktop"];
        return new[] { GLib.Functions.GetUserDataDir() }.Concat(GLib.Functions.GetSystemDataDirs()).Concat(exports)
            .Select(dir => Path.Combine(dir, "applications"))
            .Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<string> Files(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.desktop", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            : [];

    private static Entry? Parsed(string file)
    {
        using var keys = GLib.KeyFile.New();
        try
        {
            if (!keys.LoadFromFile(file, GLib.KeyFileFlags.None) || Text(keys, "Type") != "Application" || Text(keys, "Hidden") == "true"
                || !keys.HasKey(Group, "Name"))
            {
                return null;
            }

            var title = keys.GetLocaleString(Group, "Name", null);
            var command = Command(Text(keys, "Exec"));
            var program = command is null ? null : Located(command);
            // A reverse-DNS id's last part, as org.gnome.Nautilus's, is its program's name; a version's, as python3.12's, is not.
            var id = Path.GetFileNameWithoutExtension(file);
            var parts = id.Split('.');
            string?[] names = [command is null ? null : Path.GetFileName(command), program is null ? null : Path.GetFileName(program),
                Text(keys, "TryExec") is { } tried ? Path.GetFileName(tried) : null, Text(keys, "StartupWMClass"), id, parts.Length > 2 ? parts[^1] : null];
            var folder = program is null ? null : Path.GetDirectoryName(program);
            return new Entry(title, Text(keys, "Icon"), [.. names.OfType<string>().Where(name => name.Length > 0)], folder)
            {
                Unlisted = Text(keys, "NoDisplay") == "true",
            };
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    private static string? Text(GLib.KeyFile keys, string key) => keys.HasKey(Group, key) ? keys.GetString(Group, key) : null;

    // The program an entry's command runs: past env and its variables, Flatpak's --command, and none for a shell's or an
    // interpreter's, whose script is the program.
    private static string? Command(string? exec)
    {
        var words = (exec ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => word.Trim('"', '\'')).ToList();
        var at = 0;
        while (at < words.Count && (Path.GetFileName(words[at]) == "env" || words[at].Contains('=', StringComparison.Ordinal) || words[at].StartsWith('-')))
        {
            at++;
        }

        if (at == words.Count)
        {
            return null;
        }

        var program = Path.GetFileName(words[at]);
        return program == "flatpak" ? words.FirstOrDefault(word => word.StartsWith("--command=", StringComparison.Ordinal))?["--command=".Length..]
            : OsPrograms.IsHost(program) ? null
            : words[at];
    }

    // Where the command's program is, past its links, as the process's own path names it.
    private static string? Located(string command)
    {
        var found = Path.IsPathRooted(command) ? command : GLib.Functions.FindProgramInPath(command);
        try
        {
            return found is null || !File.Exists(found) ? found : File.ResolveLinkTarget(found, returnFinalTarget: true)?.FullName ?? found;
        }
        catch (IOException)
        {
            return found;
        }
    }

    // The icon as the theme draws it at 64 pixels, sharp on a scaled screen; none where the theme has no such icon.
    private static byte[]? IconOf(string? icon)
    {
        if (icon is null || Gdk.Display.GetDefault() is not { } display)
        {
            return null;
        }

        var theme = Gtk.IconTheme.GetForDisplay(display);
        if (Path.IsPathRooted(icon) ? !File.Exists(icon) : !theme.HasIcon(icon))
        {
            return null;
        }

        using var gicon = Gio.Functions.IconNewForString(icon);
        using var paintable = theme.LookupByGicon(gicon, IconSize, 1, Gtk.TextDirection.None, Gtk.IconLookupFlags.None);
        using var snapshot = Gtk.Snapshot.New();
        paintable.Snapshot(snapshot, IconSize, IconSize);
        // GirCore's render node holds no GObject, and frees itself as .NET collects it.
        var node = snapshot.ToNode();
        if (node is null)
        {
            return null;
        }

        using var picture = new Picture(IconSize, IconSize);
        using (var cr = new Cairo.Context(picture.Surface))
        {
            node.Draw(cr);
        }

        return picture.Png();
    }

    private sealed record Entry(string Name, string? Icon, IReadOnlyList<string> Names, string? Folder)
    {
        public bool Unlisted { get; init; }
    }
}

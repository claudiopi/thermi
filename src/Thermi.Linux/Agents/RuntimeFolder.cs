namespace Thermi.Linux.Agents;

/// <summary>
/// thermi's folder in the session's runtime folder, which ends with the session. GLib falls back to the cache folder where
/// the session has none, which outlives it: none is kept then.
/// </summary>
internal static class RuntimeFolder
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>The path of <paramref name="name"/> in thermi's folder, or null where the session has no runtime folder.</summary>
    public static string? File(string name) => Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 }
        ? Path.Combine(GLib.Functions.GetUserRuntimeDir(), "thermi", name)
        : null;

    /// <summary>
    /// Writes <paramref name="content"/> as <paramref name="name"/> whole, for another program to read, and gives its path;
    /// null where the session has no runtime folder, or thermi's folder there is not its own alone.
    /// </summary>
    public static string? Write(string name, Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (File(name) is not { } file)
        {
            return null;
        }

        // A folder another user could write to, or a link to one, could swap the file before its reader opens it; the new
        // file takes the old one's name in one rename, which replaces a link rather than follow it.
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(file)!, OwnerOnly);
        if (folder.LinkTarget is not null || (folder.UnixFileMode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != UnixFileMode.None)
        {
            return null;
        }

        var written = $"{file}.{Environment.ProcessId}";
        using (var stream = new FileStream(written, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            content.CopyTo(stream);
        }

        System.IO.File.Move(written, file, overwrite: true);
        return file;
    }
}

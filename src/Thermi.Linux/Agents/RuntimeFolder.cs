namespace Thermi.Linux.Agents;

/// <summary>
/// thermi's folder in the session's runtime folder, which ends with the session. GLib falls back to the cache folder where
/// the session has none, which outlives it: none is kept then.
/// </summary>
internal static class RuntimeFolder
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode Others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>The path of <paramref name="name"/> in thermi's folder, or null where the session has no runtime folder.</summary>
    public static string? File(string name) => Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 }
        ? Path.Combine(GLib.Functions.GetUserRuntimeDir(), "thermi", name)
        : null;

    /// <summary>
    /// Writes <paramref name="content"/> as <paramref name="name"/> whole, for another program to read, and gives its path;
    /// null where the session has no runtime folder of its owner's alone, or thermi's folder there is not its own.
    /// </summary>
    public static string? Write(string name, Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (File(name) is not { } file || Owned(Path.GetDirectoryName(file)!) is not { } folder)
        {
            return null;
        }

        // A name no one could have taken before, as a file planted while the folder was another's to write, which the new
        // file then replaces in one rename, a link too rather than follow it.
        var written = Path.Combine(folder, $"{name}.{Guid.NewGuid():N}");
        using (var stream = new FileStream(written, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            content.CopyTo(stream);
        }

        System.IO.File.Move(written, file, overwrite: true);
        return file;
    }

    // Another user who could write to the runtime folder or thermi's, or a link to one, could swap a file before its
    // reader opens it. thermi's folder made before, under a desktop's umask of 002 as Ubuntu's, is its group's to write
    // too: only its owner may take that back, which proves the folder thermi's.
    private static string? Owned(string folder)
    {
        var runtime = new DirectoryInfo(Path.GetDirectoryName(folder)!);
        if (!runtime.Exists || runtime.LinkTarget is not null || (runtime.UnixFileMode & Others) != UnixFileMode.None)
        {
            return null;
        }

        var made = Directory.CreateDirectory(folder, OwnerOnly);
        if (made.LinkTarget is not null)
        {
            return null;
        }

        try
        {
            if ((made.UnixFileMode & Others) != UnixFileMode.None)
            {
                System.IO.File.SetUnixFileMode(folder, OwnerOnly);
            }

            return made.FullName;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}

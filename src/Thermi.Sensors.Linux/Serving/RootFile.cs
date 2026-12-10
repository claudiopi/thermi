namespace Thermi.Sensors.Linux.Serving;

/// <summary>
/// A file under <c>/etc</c> that a verb run as root through pkexec swaps in whole, so apt, dnf or the service reading it
/// meanwhile never sees half of it.
/// </summary>
internal static class RootFile
{
    /// <summary>Root writes it, and everyone reads it.</summary>
    public const UnixFileMode Readable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    /// <summary>Writes <paramref name="text"/> beside <paramref name="path"/>, already with <paramref name="mode"/>, then moves it over.</summary>
    public static void Replace(string path, string text, UnixFileMode mode)
    {
        // Created with its mode, never first with the person's umask, which pkexec keeps: a file that umask left writable,
        // opened by them before a later chmod, would keep a handle that writes what root then trusts.
        var next = path + ".new";
        File.Delete(next);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = mode };
        using (var stream = new FileStream(next, options))
        {
            // The umask can only have narrowed it, which would hide the file from the window that reads it as the person.
            File.SetUnixFileMode(stream.SafeFileHandle, mode);
            using var writer = new StreamWriter(stream);
            writer.Write(text);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(next, path, overwrite: true);
    }
}

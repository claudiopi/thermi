namespace Thermi.App.SettingsFile;

/// <summary>A file opened with no share as a lock between processes, which the OS lets go with a process that dies.</summary>
internal static class ProcessLock
{
    // Windows' sharing and lock violations, and the EWOULDBLOCK .NET gives as the code of a file another process flocks.
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int LinuxWouldBlock = 11;
    private const int MacWouldBlock = 35;

    /// <summary>
    /// The lock, held until it is disposed, or null while another holds it; any other failure is thrown. Opened to read
    /// alone, so one a <c>sudo</c> made is still the person's to take.
    /// </summary>
    public static FileStream? TryTake(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None);
        }
        catch (IOException ex) when (HeldElsewhere(ex))
        {
            return null;
        }
    }

    /// <summary>Only a share or a lock another process holds: any other failure is no holder elsewhere.</summary>
    public static bool HeldElsewhere(IOException error) => OperatingSystem.IsWindows()
        ? (error.HResult & 0xFFFF) is SharingViolation or LockViolation
        : error.HResult == (OperatingSystem.IsMacOS() ? MacWouldBlock : LinuxWouldBlock);
}

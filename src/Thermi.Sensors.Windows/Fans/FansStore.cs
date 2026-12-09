using System.Security.AccessControl;
using Thermi.Core.Fans;
using Thermi.Sensors.Windows.Updates;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// The service's <c>fans.json</c>, in <c>%ProgramData%\thermi</c>: read and written only while that folder is one only
/// administrators change, as a user who could write it could have the service hold any fan, and itself readable by SYSTEM
/// and administrators alone. Each write lands whole, through a file beside it moved over it, so a crash mid-write leaves
/// the last one.
/// </summary>
internal sealed class FansStore(string folder, FolderAccess access)
{
    public const string Name = "fans.json";

    public string Path { get; } = System.IO.Path.Combine(folder, Name);

    /// <summary>Whether the folder is one only administrators change, without which no fan is ever set.</summary>
    public bool Held() => access.AdminsOnly(folder);

    /// <summary>
    /// The file, an empty one where none was written yet, or null for one broken, too long, unreadable or in a folder that
    /// no longer holds, which is never read as no fans held.
    /// </summary>
    public FansFile? Read()
    {
        try
        {
            if (!Held())
            {
                return null;
            }

            if (!File.Exists(Path))
            {
                return new FansFile();
            }

            var info = new FileInfo(Path);
            return info.Length > FansFile.MaxLength ? null : FansFile.Read(File.ReadAllText(Path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the file whole, or answers false, the file as it was, where the folder no longer holds or the write fails.</summary>
    public bool Write(FansFile file)
    {
        try
        {
            if (!Held())
            {
                return false;
            }

            var next = Path + ".new";
            var security = access.Private();
            var options = FileOptions.WriteThrough;
            using (var stream = new FileInfo(next).Create(FileMode.Create, FileSystemRights.FullControl, FileShare.None, 4096, options, security))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(file.Write());
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(next, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

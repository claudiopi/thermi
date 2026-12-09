using System.Globalization;
using Thermi.Core.Fans;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// The service's <c>fans.json</c>, in the folder its unit's <c>StateDirectory</c> makes, <c>/var/lib/thermi</c>, which
/// systemd gives the service's user alone: read and written only while no one else may change that folder, as a user who
/// could write it could have the service hold any fan, and itself readable by root and the service's user alone. Each
/// write lands whole, through a file beside it moved over it, so a crash mid-write leaves the last one; and no error of
/// its folder or files ever ends the service. Beside it, the last calibration's number the service ran.
/// </summary>
internal sealed class FansStore(string folder)
{
    public const string Name = "fans.json";

    private const string CalibratedName = "fans-calibrated";

    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const UnixFileMode OthersWrite = UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    public string Path { get; } = System.IO.Path.Combine(folder, Name);

    /// <summary>The store in the folder systemd made for the service's unit, or null outside the unit, which sets no fan.</summary>
    public static FansStore? OfUnit() =>
        Environment.GetEnvironmentVariable("STATE_DIRECTORY") is { Length: > 0 } folders ? new FansStore(folders.Split(':')[0]) : null;

    /// <summary>Whether the folder is one no one but its owner changes, without which no fan is ever set.</summary>
    public bool Held()
    {
        try
        {
            return Directory.Exists(folder) && (File.GetUnixFileMode(folder) & OthersWrite) == UnixFileMode.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The file, an empty one where none was written yet, or null for one broken, too long, unreadable or in a folder that
    /// no longer holds, which is never read as no fans held.
    /// </summary>
    public FansFile? Read()
    {
        try
        {
            return !Held() ? null
                : !File.Exists(Path) ? new FansFile()
                : new FileInfo(Path).Length > FansFile.MaxLength ? null
                : FansFile.Read(File.ReadAllText(Path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the file whole, or answers false, the file as it was, where the folder no longer holds or the write fails.</summary>
    public bool Write(FansFile file) => Replace(Path, file.Write());

    /// <summary>The last calibration's number the service ran, 0 before the first.</summary>
    public int Calibrated()
    {
        try
        {
            var file = System.IO.Path.Combine(folder, CalibratedName);
            return Held() && File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? number
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Keeps the last calibration's number run, so it runs once; false where it could not be written.</summary>
    public bool Calibrated(int number) =>
        Replace(System.IO.Path.Combine(folder, CalibratedName), number.ToString(CultureInfo.InvariantCulture));

    private bool Replace(string path, string text)
    {
        try
        {
            if (!Held())
            {
                return false;
            }

            var next = path + ".new";
            File.Delete(next);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = Private };
            using (var stream = new FileStream(next, options))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(text);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(next, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

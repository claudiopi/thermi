using Thermi.App.SettingsFile;
using Thermi.Core.Updates.Choice;

namespace Thermi.App.Releases;

/// <summary>
/// The person's choice over the notice of a new version where nothing else keeps it, Linux with no repository of thermi's:
/// <see cref="NoticeChoice.FileName"/> beside the settings, written by the window as the person, with no prompt, and read
/// by the notice before each ask, so a change needs no restart.
/// </summary>
internal sealed class NoticeFile(string path)
{
    /// <summary>The person's own, in the settings folder, <c>$XDG_CONFIG_HOME/thermi</c> or <c>~/.config/thermi</c> on Linux.</summary>
    public static NoticeFile OfPerson { get; } = new(Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, NoticeChoice.FileName));

    /// <summary>Whether the notice is on; a file that cannot be read now turns nothing off.</summary>
    public bool On()
    {
        try
        {
            return NoticeChoice.On(File.Exists(path) ? File.ReadAllText(path) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Writes the choice whole, aside under a name of this write's own and moved in, so the notice never reads half of it;
    /// an <see cref="IOException"/> or an <see cref="UnauthorizedAccessException"/> says why it could not.
    /// </summary>
    public void Write(bool on)
    {
        var aside = $"{path}.{Guid.NewGuid():N}";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(aside, NoticeChoice.Write(on));
            File.Move(aside, path, overwrite: true);
        }
        finally
        {
            File.Delete(aside);
        }
    }
}

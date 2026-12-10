using Microsoft.Extensions.Logging;

namespace Thermi.App.Releases;

/// <summary>
/// A small file of the person's written whole: aside, under a name of this write's own, then moved in, so another overlay
/// or the notice of a new version never reads half of it.
/// </summary>
internal static partial class WholeFile
{
    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/>, its folder made first; an <see cref="IOException"/> or an
    /// <see cref="UnauthorizedAccessException"/> says why it could not.
    /// </summary>
    public static async Task WriteAsync(string path, string text, ILogger log, CancellationToken stop)
    {
        var aside = $"{path}.{Guid.NewGuid():N}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(aside, text, stop);
            File.Move(aside, path, overwrite: true);
        }
        finally
        {
            Delete(aside, log);
        }
    }

    // Once moved in, the aside is gone, which File.Delete passes over; a write that failed leaves it behind.
    private static void Delete(string aside, ILogger log)
    {
        try
        {
            File.Delete(aside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NotDeleted(log, aside, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete {Path}, written aside")]
    private static partial void NotDeleted(ILogger logger, string path, Exception error);
}

using Thermi.Core.Updates;

namespace Thermi.Sensors.Windows.Updates;

/// <summary>A zip downloaded and checked, held open so nothing changes it before it is unpacked; or why it was refused.</summary>
internal sealed record Download(FileStream? Zip, string? Refused);

/// <summary>The Windows service's downloads, into its update folder, which only administrators change.</summary>
internal sealed partial class ManifestClient
{
    /// <summary>
    /// Downloads <paramref name="package"/> into a new file in <paramref name="folder"/>, reading no more than its signed
    /// size and hashing as it writes, the file opened for this process alone and deleted when it is closed.
    /// </summary>
    public async Task<Download> DownloadAsync(Package package, InstallFolder folder, CancellationToken stop)
    {
        if (new DriveInfo(folder.Top).AvailableFreeSpace < package.Size * FreeSpace)
        {
            return new Download(null, $"the disk has less than {FreeSpace} times the zip's {package.Size} bytes free");
        }

        if (!folder.AdminsOnly(folder.Update))
        {
            return new Download(null, $"{folder.Update} is not a folder only its owners change");
        }

#pragma warning disable CA2000 // Handed to the caller once checked, and disposed in the finally below otherwise.
        FileStream? zip = NewZip(folder.Update);
#pragma warning restore CA2000
        try
        {
            var refused = await FetchAsync(package, zip, stop);
            if (refused is not null)
            {
                return new Download(null, refused);
            }

            zip.Position = 0;
            var held = zip;
            zip = null;
            return new Download(held, null);
        }
        finally
        {
            if (zip is not null)
            {
                await zip.DisposeAsync();
            }
        }
    }
}

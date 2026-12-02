using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using Thermi.Cli.Reports;
using Thermi.Core.Privacy;
using Thermi.Trust;
using Windows.Win32;
using Windows.Win32.System.SystemInformation;

namespace Thermi.Windows.Agents;

/// <summary>
/// What a report gathers of Windows': the Application log's events of thermi's source and of Windows' crash events, the
/// folder of the logs the processes that run for the PC write, and what names the PC and its person that no pattern
/// finds, the 8.3 short form of the person's folder and the Wi-Fi networks Windows knows.
/// </summary>
internal static class WindowsReport
{
    // WLAN API's version 2, Windows Vista's and every one since.
    private const uint WlanVersion = 2;

    private const string Untrusted =
        "It, or thermi's folder above it, is one another user than an administrator could change, so its logs could be links to anyone's files.";

    private const string NoFolder = "There is no such folder yet.";

    /// <summary>
    /// The PC's log folder in <paramref name="programData"/>, which every user reads
    /// (<c>docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md</c>), and why its logs are not taken where
    /// another user could have changed it or thermi's above it; none in a per-user install, whose processes log to the
    /// person's own folder. <paramref name="adminsOnly"/> is <c>AdminFolder.AdminsOnly</c> but where a test trusts its own
    /// account too.
    /// </summary>
    /// <remarks>
    /// <c>thermi</c> is checked whenever it is there, and with none none is read: a user who may change or make it could make
    /// <c>logs</c> after the check.
    /// </remarks>
    public static PcLogFolder? PcLogs(string programData, bool perUser, Func<string, bool>? adminsOnly = null)
    {
        if (perUser)
        {
            return null;
        }

        var only = adminsOnly ?? (path => AdminFolder.AdminsOnly(path));
        var thermi = Path.Combine(programData, "thermi");
        var logs = Path.Combine(thermi, "logs");
        if (!Directory.Exists(thermi))
        {
            return new PcLogFolder(logs, NoFolder);
        }

        return new PcLogFolder(logs, only(thermi) && (!Directory.Exists(logs) || only(logs)) ? null : Untrusted);
    }

    /// <summary>
    /// The folders the service's dumps were in before the service set them aside as not only administrators', which a user may
    /// have made and owns: <c>thermi\dumps.aside-*</c> and <c>thermi.aside-*</c> named as the service names them, or none
    /// where they cannot be listed.
    /// </summary>
    public static IReadOnlyList<string> AsideDumps(string programData)
    {
        try
        {
            var thermi = Path.Combine(programData, "thermi");
            var inside = Directory.Exists(thermi) ? Directory.EnumerateDirectories(thermi, "dumps.aside-*") : [];
            var beside = Directory.EnumerateDirectories(programData, "thermi.aside-*");
            return [.. inside.Concat(beside).Where(SetAsideName).Order(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // The service names a folder it sets aside as the folder, .aside- and 16 hexadecimal digits; any user may make one
    // named otherwise, as to fill a report with names of their choosing.
    private static bool SetAsideName(string folder)
    {
        const string Aside = ".aside-";
        var name = Path.GetFileName(folder);
        var at = name.IndexOf(Aside, StringComparison.Ordinal);
        return at > 0 && name.Length == at + Aside.Length + 16 && name[(at + Aside.Length)..].All(char.IsAsciiHexDigit);
    }

    /// <summary>Each event of thermi's source and of Windows' crash events since <paramref name="since"/>, as its XML.</summary>
    public static IReadOnlyList<string> Events(DateTimeOffset since)
    {
        var sources = string.Join(" or ", EventLines.Crashes.Prepend(EventLines.Source).Select(source => $"@Name='{source}'"));
        var from = since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        var query = new EventLogQuery("Application", PathType.LogName, $"*[System[Provider[{sources}] and TimeCreated[@SystemTime>='{from}']]]");
        var events = new List<string>();
        try
        {
            using var reader = new EventLogReader(query);
            for (var record = reader.ReadEvent(); record is not null; record = reader.ReadEvent())
            {
                using (record)
                {
                    events.Add(record.ToXml());
                }
            }
        }
        catch (EventLogException ex)
        {
            throw new IOException(ex.Message, ex);
        }

        return events;
    }

    /// <summary>The PC's name, the person's, their folder by its full path and its short form, and the Wi-Fi networks Windows knows.</summary>
    public static PersonalFacts Personal()
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new PersonalFacts
        {
            Pc = Environment.MachineName,
            Hosts = [.. new[] { Named(COMPUTER_NAME_FORMAT.ComputerNameDnsHostname), Named(COMPUTER_NAME_FORMAT.ComputerNameDnsDomain) }.OfType<string>()],
            User = Environment.UserName,
            Folders = [folder, .. ShortForm(folder) is { } named && named != folder ? [named] : Array.Empty<string>()],
            WiFi = WiFi(),
        };
    }

    // The PC's DNS host name, which the 15 letters of its NetBIOS name may cut, or its domain's; null where it has none.
    private static string? Named(COMPUTER_NAME_FORMAT format)
    {
        Span<char> named = stackalloc char[256];
        var length = (uint)named.Length;
        return PInvoke.GetComputerNameEx(format, named, ref length) && length > 0 ? named[..(int)length].ToString() : null;
    }

    // The folder's 8.3 name, its own cut to six letters and ~1, which old programs and some paths Windows writes use.
    private static string? ShortForm(string folder)
    {
        Span<char> named = stackalloc char[1024];
        var length = PInvoke.GetShortPathName(folder, named);
        return length is > 0 and < 1024 ? named[..(int)length].ToString() : null;
    }

    // The profiles of every wireless adapter, by the names Windows shows, its networks' names. A PC with no Wi-Fi, or with
    // its service stopped, knows none.
    private static List<string> WiFi()
    {
        try
        {
            var opened = PInvoke.WlanOpenHandle(WlanVersion, out _, out var handle);
            using (handle)
            {
                return opened == 0 ? Profiles(handle) : [];
            }
        }
        catch (DllNotFoundException)
        {
            // A Windows Server without its wireless feature has no WLAN API at all.
            return [];
        }
    }

    private static unsafe List<string> Profiles(SafeHandle wlan)
    {
        var names = new List<string>();
        if (PInvoke.WlanEnumInterfaces(wlan, out var interfaces) != 0)
        {
            return names;
        }

        try
        {
            foreach (var adapter in interfaces->InterfaceInfo.AsSpan((int)interfaces->dwNumberOfItems))
            {
                if (PInvoke.WlanGetProfileList(wlan, adapter.InterfaceGuid, out var profiles) != 0)
                {
                    continue;
                }

                foreach (var profile in profiles->ProfileInfo.AsSpan((int)profiles->dwNumberOfItems))
                {
                    names.Add(profile.strProfileName.ToString());
                }

                PInvoke.WlanFreeMemory(profiles);
            }
        }
        finally
        {
            PInvoke.WlanFreeMemory(interfaces);
        }

        return names;
    }
}

using System.Runtime.InteropServices;
using Thermi.App.Gestures;
using Thermi.Core.Translations;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Threading;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace Thermi.Windows.Tray;

/// <summary>
/// The jump list of thermi's own icon, on Start's entry and on the button pinned to the taskbar: the user tasks of
/// <see cref="Launches.Tasks"/>, each a start of thermi with its command, titled with the text of thermi's menu. Windows
/// keeps it as it was written, for the executable the overlay runs from, which Start's shortcut starts.
/// </summary>
internal static class JumpTasks
{
    /// <summary>
    /// Writes the tasks, starting <paramref name="exe"/>, in the language of <paramref name="texts"/>, over any written
    /// before. Each COM object is let go before it returns, as the single-threaded apartment it runs in ends with it.
    /// </summary>
    public static void Write(string exe, Texts texts)
    {
        var list = (ICustomDestinationList)new DestinationList();
        var tasks = (IObjectCollection)new EnumerableObjectCollection();
        var links = new List<IShellLinkW>();
        try
        {
            foreach (var (entry, command) in Launches.Tasks)
            {
                links.Add(Task(exe, command, texts.Of(entry)));
                tasks.AddObject(links[^1]);
            }

            list.BeginList(out _, out IObjectArray removed);
            _ = Marshal.FinalReleaseComObject(removed);
            list.AddUserTasks(tasks);
            list.CommitList();
        }
        finally
        {
            links.ForEach(link => Marshal.FinalReleaseComObject(link));
            _ = Marshal.FinalReleaseComObject(tasks);
            _ = Marshal.FinalReleaseComObject(list);
        }
    }

    /// <summary>
    /// Whether the shell started this process from a shortcut, as Start's entry or a button pinned to the taskbar, which
    /// Windows tells in the start's title; the Run key's start at sign-in and a restart after a crash name none.
    /// </summary>
    public static bool StartedFromShortcut()
    {
        PInvoke.GetStartupInfo(out var start);
        return start.dwFlags.HasFlag(STARTUPINFOW_FLAGS.STARTF_TITLEISLINKNAME);
    }

    private static unsafe IShellLinkW Task(string exe, string command, string title)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(exe);
        link.SetArguments(command);
        link.SetIconLocation(exe, 0);
        var value = new PROPVARIANT();
        value.vt = VARENUM.VT_LPWSTR;
        value.pwszVal = new PWSTR((char*)Marshal.StringToCoTaskMemUni(title));
        try
        {
            var store = (IPropertyStore)link;
            store.SetValue(PInvoke.PKEY_Title, in value);
            store.Commit();
        }
        finally
        {
            _ = PInvoke.PropVariantClear(ref value);
        }

        return link;
    }
}

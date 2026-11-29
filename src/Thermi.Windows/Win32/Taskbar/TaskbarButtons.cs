using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Thermi.App.Overlay;
using Thermi.App.SettingsFile;
using Thermi.Core.Placement;
using Thermi.Core.Placement.FirstRun;
using Thermi.Windows.Logging;
using Thermi.Windows.Painting;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace Thermi.Windows.Win32.Taskbar;

/// <summary>
/// The main taskbar's buttons, read with UI Automation: Windows 11 draws them in one XAML island whose window tells none
/// of them, so only UI Automation sees where they end.
/// </summary>
internal static class TaskbarButtons
{
    // Milliseconds UI Automation may wait on the taskbar's process, well inside the first place's bound.
    private const uint Patience = 300;

    public static Task WriteFirstPlaceAsync(ConfigStore store, TimeProvider time, ILogger log) =>
        FirstPlacing.WriteAsync(store, new FirstMeasures(() => Task.Run(() => Read(log)), Desktop.Screens, () => new Painter()), time, log);

    /// <summary>
    /// Each button's box in physical pixels, read in one round trip; null where they cannot be read, so the first place
    /// goes to the corner.
    /// </summary>
    public static TaskbarThings? Read(ILogger log)
    {
        var bar = PInvoke.FindWindowEx(HWND.Null, HWND.Null, "Shell_TrayWnd", null);
        if (bar.IsNull)
        {
            return null;
        }

        var held = new List<object>();
        try
        {
            var found = Buttons(bar, held);
            var boxes = new List<PixelRect>();
            for (var at = 0; at < found.Length; at++)
            {
                var element = Held(held, found.GetElement(at));
                var box = element.CachedBoundingRectangle;
                if (!element.CachedIsOffscreen && box.right > box.left)
                {
                    boxes.Add(new PixelRect(box.left, box.top, box.right, box.bottom));
                }
            }

            return boxes.Count > 0 ? new TaskbarThings(boxes) : null;
        }
#pragma warning disable CA1031 // Any failure of UI Automation, the taskbar's own timeout among them, only leaves its things unknown: the corner.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.TaskbarUnread(ex);
            return null;
        }
        finally
        {
            held.ForEach(each => Marshal.ReleaseComObject(each));
        }
    }

    // Every button under the taskbar, with only its box and whether it shows, in one call to the taskbar's process.
    private static IUIAutomationElementArray Buttons(HWND bar, List<object> held)
    {
        var instance = Held(held, new CUIAutomation8());
        if (instance is IUIAutomation2 patient)
        {
            patient.ConnectionTimeout = Patience;
            patient.TransactionTimeout = Patience;
        }

        var automation = (IUIAutomation)instance;
        var cache = Held(held, automation.CreateCacheRequest());
        cache.AddProperty(UIA_PROPERTY_ID.UIA_BoundingRectanglePropertyId);
        cache.AddProperty(UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId);
        cache.AutomationElementMode = AutomationElementMode.AutomationElementMode_None;
        var button = Held(
            held, automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ControlTypePropertyId, (int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId));
        var root = Held(held, automation.ElementFromHandle(bar));
        return Held(held, root.FindAllBuildCache(TreeScope.TreeScope_Descendants, button, cache));
    }

    private static T Held<T>(List<object> held, T wrapper)
        where T : class
    {
        held.Add(wrapper);
        return wrapper;
    }
}

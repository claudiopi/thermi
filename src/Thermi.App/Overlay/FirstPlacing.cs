using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.App.Painting;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Placement;
using Thermi.Core.Placement.FirstRun;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.App.Overlay;

/// <summary>What a host measures for the first place; <c>Things</c> answers null where the host cannot read its taskbar.</summary>
internal sealed record FirstMeasures(Func<Task<TaskbarThings?>> Things, Func<IReadOnlyList<Screen>> Screens, Func<IOverlayPainter> Painter)
{
    /// <summary>A desktop whose panel thermi cannot read, whose first place is the corner, which needs no measure.</summary>
    public static FirstMeasures Unread { get; } =
        new(() => Task.FromResult<TaskbarThings?>(null), () => [], () => throw new InvalidOperationException("The corner needs no measure."));
}

/// <summary>
/// Writes Core's <see cref="FirstPlace"/> into the settings before the overlay shows, so it paints there from the start,
/// and only on a first start, with no settings file yet, so the person's place is never moved after. A host slower than
/// <see cref="Bound"/> to read its taskbar counts as one that cannot, so the start never waits long.
/// </summary>
internal static class FirstPlacing
{
    public static readonly TimeSpan Bound = TimeSpan.FromMilliseconds(500);

    public static async Task<Func<ThermiConfig, ThermiConfig>> PlaceAsync(FirstMeasures measures, TimeProvider time)
    {
        TaskbarThings? things;
        try
        {
            things = await measures.Things().WaitAsync(Bound, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            things = null;
        }

        var screens = measures.Screens();
        if (things is null)
        {
            return config => FirstPlace.Placed(config, screens, null, default);
        }

        return config => FirstPlace.Placed(config, screens, things, SizeOf(config, screens, measures.Painter));
    }

    public static async Task WriteAsync(ConfigStore store, FirstMeasures measures, TimeProvider time, ILogger log)
    {
        if (File.Exists(store.FilePath))
        {
            return;
        }

        var written = await store.CreateAsync(await PlaceAsync(measures, time).ConfigureAwait(false)).ConfigureAwait(false);
        if (written.Config?.Overlays is [{ Snap: { } snap }, ..])
        {
            log.FirstPlaced(snap.Spot, snap.Offset);
        }
    }

    /// <summary>
    /// The widest the overlay shows before its first reading: each value in the room of its widest form, and every item it
    /// may show, as with the window open on it, so FPS, which shows once a game starts, never grows it over the taskbar's things.
    /// </summary>
    public static TrayInput InputOf(ThermiConfig config) =>
        new(null, ServiceState.Running, CultureInfo.CurrentCulture, Texts.For(config.Language, CultureInfo.CurrentUICulture), LightTaskbar: false, "")
        {
            WindowOpen = true,
            Edited = true,

            // Only Windows measures its taskbar for the first place.
            Os = HostOs.Windows,
        };

    private static (int Width, int Height) SizeOf(ThermiConfig config, IReadOnlyList<Screen> screens, Func<IOverlayPainter> painter) =>
        OverlayPlaces.Of(config, InputOf(config), screens, painter) is [{ } first, ..] ? (first.Width, first.Height) : (0, 0);
}

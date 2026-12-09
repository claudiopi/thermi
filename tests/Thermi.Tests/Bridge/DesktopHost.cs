using Microsoft.Extensions.Logging;
using Thermi.App.Painting;
using Thermi.App.Window;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Updates;

namespace Thermi.Tests.Bridge;

/// <summary>
/// A window's host that is only its desktop, so a test asks the window's bridge what the page reads on any OS from any OS;
/// it has no monitors and no overlay, unless a test tells the hotkeys' status a running one would, and refuses what reaches
/// the desktop itself.
/// </summary>
internal sealed class DesktopHost(HostDesktop desktop) : IWindowHost
{
    public HostDesktop Desktop => desktop;

    public bool ForEveryone => false;

    private bool _signIn;

    public Task<bool> StartsAtSignIn() => Task.FromResult(_signIn);

    public Task StartAtSignIn(bool on)
    {
        _signIn = on;
        return Task.CompletedTask;
    }

    public IReadOnlyList<Screen> Screens() => [];

    public bool LightTaskbar() => false;

    public HighContrastColors? HighContrast() => null;

    /// <summary>The items of each picture its painters painted, as a preview shows them, the last last.</summary>
    public List<IReadOnlyList<OverlayItem>> Painted { get; } = [];

    // An item 40 px wide and 20 high, for an overlay no monitor shows.
    public IOverlayPainter Painter() => new MeasuringPainter((items, _, scale) => new((int)(items.Count * 40 * scale), (int)(20 * scale)), Painted);

    public double? BaseClock() => null;

    public IReadOnlySet<int> AltGrKeys() => new HashSet<int>();

    public bool HotkeyHeld(string combination, HotkeysConfig? own) => false;

    /// <summary>Which hotkeys a running overlay could not take, as <c>Hotkeys.Status</c> says it; null while none runs.</summary>
    public long? Hotkeys { get; set; }

    public long? HotkeyStatus() => Hotkeys;

    public bool OverlayRunning() => Hotkeys is not null;

    public void RestHotkeys(bool rest)
    {
        // No overlay holds hotkeys here.
    }

    public void Editing(int? overlay, string? selected, string? pointed)
    {
        // No overlay shows what is edited here.
    }

    public void ExitThermi() => throw Refused();

    public Task<bool> StartOverlay() => throw Refused();

    public void Caption(CaptionAction action) => throw Refused();

    public void Open(string target, ILogger log) => throw Refused();

    public bool Copy(string text) => throw Refused();

    public Task<string?> Paste() => throw Refused();

    /// <summary>
    /// The path the save dialog answers for the file name it proposes, the name and extension it was given, as a real save
    /// panel proposes them, null as cancelled; with none, the dialog is refused.
    /// </summary>
    public Func<string, string?>? Saves { get; init; }

    public Task<string?> SaveFile(string kind, string extension, string name) =>
        Saves is { } saves ? Task.FromResult(saves(name + extension)) : throw Refused();

    public Task<string?> OpenFile(string kind, string extension) => throw Refused();

    public Task<DriverInstall> InstallDriver() => throw Refused();

    public Task<bool> StartService() => throw Refused();

    public Task<bool> InstallExtension() => throw Refused();

    /// <summary>The line on updates About reads, as the service's state makes it.</summary>
    public UpdateLine Line { get; set; } = new(UpdateLineKind.NotUpdating, Beta: false);

    public UpdateLine Updates() => Line;

    /// <summary>How many checks for updates the window asked for.</summary>
    public int Checks { get; private set; }

    public void CheckUpdates() => Checks++;

    /// <summary>How a change of the updates switch or channel ends, as the OS's prompt and its writing make it.</summary>
    public UpdatesChange Change { get; set; } = UpdatesChange.Failed;

    public Task<UpdatesChange> SetAutoUpdates(bool on) => Task.FromResult(Change);

    public Task<UpdatesChange> SetUpdateChannel(bool beta) => Task.FromResult(Change);

    public void RestartToUpdate(DesktopPickEventArgs at) => throw Refused();

    public AgentsView Agents(ValueFormat format, TimeZoneInfo zone) => new("", "", []);

    private static NotSupportedException Refused() => new("A test's desktop host reaches no desktop.");
}

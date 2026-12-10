using Microsoft.Extensions.Logging;
using Thermi.App.Archive;
using Thermi.App.Painting;
using Thermi.App.Processes;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Frames;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;

namespace Thermi.App.Window;

/// <summary>
/// What the window's bridge asks of its OS, which each host answers its own way: the monitors and the desktop's mode, the
/// painter, the overlay's hotkeys and its link, the clipboard and the file dialogs, starting at sign-in, the fixes, and the
/// updates. <see cref="PageBridge"/> decides the rest alike on every OS. Used on the window's thread alone.
/// </summary>
internal interface IWindowHost
{
    /// <summary>The OS, and what its desktop says now, which picks the fixes and texts the page shows.</summary>
    HostDesktop Desktop { get; }

    /// <summary>Whether the sensors were installed for this user alone, whose fixes install them for everyone.</summary>
    bool ForEveryone { get; }

    IReadOnlyList<Screen> Screens();

    /// <summary>Whether the taskbar, or the desktop's panel, is light, which the overlay's default look follows.</summary>
    bool LightTaskbar();

    /// <summary>The desktop's high contrast colors, null while it has none.</summary>
    HighContrastColors? HighContrast();

    IOverlayPainter Painter();

    /// <summary>The CPU's base clock in MHz, which a clock's meter reads against, null where the OS does not say.</summary>
    double? BaseClock();

    /// <summary>The keys AltGr types a character with on the keyboard layout now, which no Ctrl+Alt hotkey may take.</summary>
    IReadOnlySet<int> AltGrKeys();

    /// <summary>Whether another program holds <paramref name="combination"/>, which thermi's own <paramref name="own"/> do not.</summary>
    bool HotkeyHeld(string combination, HotkeysConfig? own);

    /// <summary>Asks the overlay which hotkeys it could not take, null when none answers. Called off the window's thread.</summary>
    long? HotkeyStatus();

    bool OverlayRunning();

    void RestHotkeys(bool rest);

    /// <summary>Tells the overlay what the page edits, so it marks it.</summary>
    void Editing(int? overlay, string? selected, string? pointed);

    /// <summary>Whether thermi starts at sign-in, as "Start with Windows" or "Start at sign-in" sets it.</summary>
    Task<bool> StartsAtSignIn();

    /// <summary>Turns start at sign-in on or off: an <see cref="IOException"/> when the OS refused.</summary>
    Task StartAtSignIn(bool on);

    /// <summary>Asks the overlay to close, and then closes the window.</summary>
    void ExitThermi();

    /// <summary>Starts the overlay, which the window's process never is: false when it did not start.</summary>
    Task<bool> StartOverlay();

    /// <summary>Does what the page's own caption asks of the window, where the OS draws none.</summary>
    void Caption(CaptionAction action);

    /// <summary>Opens a file or a link in the desktop's own program for it; one it cannot open is logged.</summary>
    void Open(string target, ILogger log);

    /// <summary>
    /// Opens a text file thermi installed, where the desktop may have no program for its kind, as Windows for a <c>.md</c>;
    /// <paramref name="online"/> is the same text's link, for a desktop that cannot open the file.
    /// </summary>
    void OpenText(string path, string online, ILogger log) => Open(path, log);

    /// <summary>Puts <paramref name="text"/> on the clipboard: false when the desktop refused it.</summary>
    bool Copy(string text);

    /// <summary>The clipboard's text, null when it holds none or the desktop refused it.</summary>
    Task<string?> Paste();

    /// <summary>
    /// The path a file is saved to, from the desktop's own dialog over the window, which proposes <paramref name="name"/>
    /// followed by <paramref name="extension"/>, its dot included, as <c>.csv</c>: null when cancelled.
    /// </summary>
    Task<string?> SaveFile(string kind, string extension, string name);

    /// <summary>The path of the file picked in the desktop's own dialog over the window: null when cancelled.</summary>
    Task<string?> OpenFile(string kind, string extension);

    /// <summary>The fixes of a CPU sensor that reads nothing without the driver, where the OS has one.</summary>
    Task<DriverInstall> InstallDriver();

    /// <summary>Starts the stopped sensor service, behind the desktop's own prompt for administrator rights where it needs them.</summary>
    Task<bool> StartService();

    /// <summary>Installs or turns on the desktop's extension the overlay needs, where it needs one.</summary>
    Task<bool> InstallExtension();

    /// <summary>Takes one of a Mac's fixes, which no other OS offers.</summary>
    Task<FixAnswer> Fix(HostFix fix) => Task.FromResult(FixAnswer.Failed);

    UpdateLine Updates();

    void CheckUpdates();

    /// <summary>
    /// Restarts thermi into the update that waits, and closes the window, when one waits; the window comes back
    /// <paramref name="at"/> its page on the new version, or on About where the restart did not happen.
    /// </summary>
    void RestartToUpdate(DesktopPickEventArgs at);

    /// <summary>
    /// The processes running with a window, each named by its program and whether the OS knows it as a game; none where the
    /// window's process cannot list them.
    /// </summary>
    IReadOnlyList<AppName> RunningApps() => [];

    /// <summary>The OS's processes, as the window lists and ends the busiest; none where this OS's are not listed yet.</summary>
    IProcesses? Processes() => null;

    /// <summary>The fans, as the Fans page sets them; null where thermi sets no fans on this OS, as on a Mac.</summary>
    Fans.IFans? Fans() => null;

    /// <summary>
    /// The updates switch and channel General shows, read where this OS keeps them; null on a host that reads none yet,
    /// whose rows General leaves out rather than say something of the install it does not know.
    /// </summary>
    UpdatesSwitch? AutoUpdates() => null;

    /// <summary>Writes the switch where this OS keeps it, behind the OS's prompt where it needs one.</summary>
    Task<UpdatesChange> SetAutoUpdates(bool on) => Task.FromResult(UpdatesChange.Failed);

    /// <summary>Writes the channel beside the switch, beta or else stable, by the same means.</summary>
    Task<UpdatesChange> SetUpdateChannel(bool beta) => Task.FromResult(UpdatesChange.Failed);

    /// <summary>
    /// Whether thermi checks for its updates itself, so a switch turned on or a channel changed asks for a check: not on
    /// Linux, whose system's updater takes thermi's versions at its own next check.
    /// </summary>
    bool ChecksUpdates => Desktop.Os != HostOs.Linux;

    /// <summary>The AI agents section: where thermi-cli is, the PATH, and the agents' log.</summary>
    AgentsView Agents(ValueFormat format, TimeZoneInfo zone);
}

/// <summary>
/// What the window opens with on any OS: the overlay asked for, counted from 1 or 0 for none, its texts, the clock, the
/// sensors, the settings file, the log, the history's folder, and the fan finder's load, which tests replace so they never load the CPU.
/// </summary>
internal sealed record PageStart(int Overlay, Texts Texts, TimeProvider Time, ISensorFeed Sensors, string SettingsPath, ILogger Log)
{
    public required Action<CancellationToken> Load { get; init; }

    /// <summary>True with <c>--pseudo</c>, whose texts stay whatever language the settings choose.</summary>
    public bool Pseudo { get; init; }

    /// <summary>The item of <see cref="Overlay"/> the window opens on, as a double-click on a value asks, or null for the overlay.</summary>
    public string? Item { get; init; }

    /// <summary>What the window opens on past the overlay: its item, with <c>--size</c> its Size row, with <c>--processes</c> the busiest.</summary>
    public SelectHow How { get; init; } = SelectHow.DoubleClick;

    /// <summary>True with <c>--welcome</c>: the window opens on the welcome, as thermi's first start asks.</summary>
    public bool Welcome { get; init; }

    /// <summary>The folder of the history an item's chart reaches back through, the person's own unless a test gives its own.</summary>
    public string History { get; init; } = ArchiveFolder.Default;

    /// <summary>Whether the window runs raised, as an administrator or root, which clears no history.</summary>
    public bool Raised { get; init; }
}

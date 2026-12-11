using Thermi.Core.Look;
using Thermi.Core.Search;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Core.Bridge;

/// <summary>
/// Everything the settings window's page asks of C#, and the only way it reaches it
/// (<c>docs/adr/0007-settings-window-in-webview2-and-react.md</c>). The page's TypeScript for it is generated from this
/// interface in the build, so a change that breaks either side fails it; the page holds no rule, and every answer is
/// C#'s. An overlay is counted from 0, as the settings list them; a refusal is its text's key, like "Refusal.NotFound".
/// </summary>
public interface IWindowBridge
{
    /// <summary>
    /// Raised when anything the page reads may have changed: the settings, the service, the finder, the desktop; with
    /// <see cref="WindowChangeEventArgs.Sensors"/> when the sensors or the service may have.
    /// </summary>
    event EventHandler<WindowChangeEventArgs>? Changed;

    /// <summary>
    /// Raised for each second's new readings that changed nothing else, with the view and the status they give, so the
    /// page reads again only what reads the readings, as a chart.
    /// </summary>
    event EventHandler<WindowReadingsEventArgs>? Readings;

    /// <summary>A value or an overlay's edge clicked or pointed at on a real overlay.</summary>
    event EventHandler<DesktopPickEventArgs>? Picked;

    Task<ThermiConfig> Settings();

    /// <summary>Why the settings file cannot be used, or null when it can; while it cannot, every edit is refused.</summary>
    Task<ConfigProblemKind?> Problem();

    /// <summary>
    /// Applies an edit through Core's rules, as one undo step: null when it was made, else the refusal's key; for a number
    /// typed in a slider's box, what Narrator hears when it was held to the range or was no number.
    /// </summary>
    Task<string?> Edit(PageEdit edit);

    /// <summary>From true to false, as a drag from press to release, the edits are one undo step.</summary>
    Task Gesture(bool active);

    /// <summary>What Core decides the overlays show now: their pills, each item's value and level, and each sensor's value.</summary>
    Task<WindowView> View();

    /// <summary>
    /// The overlay painted as its own window paints it now, with the same scene, look, scale and painter as "Copy as image",
    /// its lines drawing the minute the overlay sent; null for an overlay the settings lack. At most <paramref name="room"/>
    /// pixels wide, the page's own, when it is more than 0: one wider is painted at the smaller scale that fits, never resampled.
    /// </summary>
    Task<OverlayPicture?> Preview(int overlay, int room);

    /// <summary>
    /// The welcome's choices at their own size, as <see cref="Presets"/> paints them for the first overlay, which the page
    /// then reads to its width; none unless the window opened on the welcome, as on thermi's first start, and none once the
    /// tips that follow it showed, so a page loaded again never shows it twice.
    /// </summary>
    Task<IReadOnlyList<PresetView>> Welcome();

    /// <summary>
    /// The presets for the overlay, each painted at most <paramref name="room"/> pixels wide, when that is more than 0, as
    /// the overlay would show it once applied in <paramref name="orientation"/>, or with none in the one where it sits
    /// calls for, at any time, as "Start from a preset…" offers them; none for an overlay the settings lack.
    /// </summary>
    Task<IReadOnlyList<PresetView>> Presets(int overlay, int room, Orientation? orientation);

    /// <summary>The tips showed: the settings keep it, outside undo, so they never show again by themselves.</summary>
    Task TipsSeen();

    /// <summary>The Fans tab was opened: the settings keep it, outside undo, so its "New" badge never shows again.</summary>
    Task FansSeen();

    /// <summary>Each look's sample for its tile, painted as the overlay paints <see cref="Look.LookSample"/> in it.</summary>
    /// <param name="scale">The page's pixels for each at 100 %, so a sample shows one of its pixels in each of the page's.</param>
    Task<LookSamples> LookSamples(double scale);

    /// <summary>An item's chart, or null for one that charts nothing, as a time, an address or a duration.</summary>
    Task<ChartView?> Chart(string id);

    /// <summary>
    /// An item's chart over a span of the history, the span held to what the history
    /// holds, 10 minutes at least, ending by now; null for an item whose chart cannot read the history, as one whose meter
    /// combines sensors. The page asks it each second while it shows: the files are read at most once a minute.
    /// </summary>
    Task<ChartView?> SpanChart(string id, SpanAsk ask);

    /// <summary>
    /// Writes the span the chart shows, its periods as drawn, to a CSV file picked in the desktop's dialog: nothing when
    /// cancelled. Null when written or cancelled, else the key of the text that says why the file refused it.
    /// </summary>
    Task<string?> ExportSpan(string id, SpanAsk ask);

    /// <summary>
    /// The games an FPS, frame time or low item's options list: the last sessions kept beside the history over the days its
    /// hours are kept, newest first, said in the window's language and the PC's time zone, each with its span for the chart
    /// to zoom to; null for any other item.
    /// </summary>
    Task<Games.GamesView?> Games(string id);

    Task<string> HistorySize();

    /// <summary>Clears the history under its lock: false when another thermi held it for a second, and nothing was cleared.</summary>
    Task<bool> ClearHistory();

    /// <summary>Ends thermi: the overlay, and then the window.</summary>
    Task ExitThermi();

    /// <summary>
    /// The apps running with a window, to mark one so FPS reads it as a game, each once by its program's name; none where
    /// the OS's window cannot list them.
    /// </summary>
    Task<IReadOnlyList<Frames.RunningApp>> RunningApps();

    /// <summary>
    /// The busiest programs by <paramref name="sort"/>, their CPU measured since the last call, which the page makes each
    /// second while it shows them; with no sort, what the last call kept is let go, and the answer is null, as where the OS's
    /// processes are not listed.
    /// </summary>
    Task<Processes.ProcessView?> Processes(Processes.ProgramSort? sort);

    /// <summary>
    /// Ends the program the last answer named <paramref name="name"/>, and every process it started: how many of its
    /// processes were left running, or null where it is no longer listed or may not be ended. A shell's row passes the
    /// start it showed, <paramref name="shown"/>, which its process must still have.
    /// </summary>
    Task<int?> EndProgram(string name, string? shown);

    /// <summary>The OS's own monitor of its processes, which the busiest page offers to open, or null where none is found.</summary>
    Task<Processes.SystemMonitor?> SystemMonitor();

    /// <summary>Opens the OS's own monitor of its processes, as the person, where one is found.</summary>
    Task OpenSystemMonitor();

    /// <summary>The icon and title of the busiest program the page last showed by <paramref name="name"/>, or null for one it did not.</summary>
    Task<Processes.ProgramFace?> ProgramFace(string name);

    /// <summary>The Fans page: fan control, why it cannot be, and each fan as the service holds it, asked each second while it shows.</summary>
    Task<Fans.Page.FansPageView> Fans();

    /// <summary>
    /// Sets a fan's choice; with no <paramref name="fan"/>, "All fans"; with no <paramref name="choice"/>, the fan back to "Same as all":
    /// the page as the service answers after it, which holds the choice within the fan's limits.
    /// </summary>
    Task<Fans.Page.FansPageView> SetFan(string? fan, Fans.FanChoice? choice);

    /// <summary>Marks a fan a pump, which only a calibration unmarks.</summary>
    Task<Fans.Page.FansPageView> MarkPump(string fan);

    /// <summary>The person's yes to thermi's first curve on an AMD card, which the page asks first and no agent may give.</summary>
    Task<Fans.Page.FansPageView> AgreeFan(string fan);

    /// <summary>"Give control back to the board": tries again to give a Gigabyte board's fans back after a crash.</summary>
    Task<Fans.Page.FansPageView> GiveFansBack();

    /// <summary>Turns fan control on or off, or calibrates the fans, behind the OS's prompt for an administrator.</summary>
    Task<Fans.Page.FanSwitchAnswer> SwitchFans(Fans.Page.FanSwitchAsk ask);

    /// <summary>Undoes the last step: what it changed back, or null when there was none.</summary>
    Task<Undone?> Undo();

    Task<Undone?> Redo();

    /// <summary>What the window shows beside the settings: the overlay, the driver, the hotkeys and the file's problem.</summary>
    Task<WindowStatus> Status();

    Task<UndoSteps> Steps();

    Task<About> About();

    /// <summary>About opened: the service is asked for a check, at most once a minute.</summary>
    Task CheckUpdates();

    /// <summary>
    /// Switches to the version ready now when About offers it, which closes the window; it opens again <paramref name="at"/>
    /// the page and overlay it was on, once the new version runs.
    /// </summary>
    Task RestartToUpdate(DesktopPickEventArgs at);

    /// <summary>
    /// Turns automatic updates on or off, behind the OS's prompt where it needs one, and after an on asks for a check where
    /// thermi checks itself, within About's once-a-minute limit.
    /// </summary>
    Task<UpdatesChange> SetAutoUpdates(bool on);

    /// <summary>Picks the beta channel, or else stable, as <see cref="SetAutoUpdates"/> turns the switch, and checks after it alike.</summary>
    Task<UpdatesChange> SetUpdateChannel(bool beta);

    /// <summary>Opens the settings file in its editor, the agents' log, or one of About's pages in the browser.</summary>
    Task Open(Opened what);

    /// <summary>The AI agents section: how to add thermi to an agent, and the last changes agents made.</summary>
    Task<Agents.AgentsView> Agents();

    /// <summary>Writes a text the page shows, as a command to paste, to Windows' clipboard: false while another app holds it.</summary>
    Task<bool> Copy(string text);

    /// <summary>Has the overlay wear the look file whose text Windows' clipboard holds: null when worn, else the refusal's key.</summary>
    Task<string?> PasteLook(int overlay);

    Task<SensorView> Snapshot();

    /// <summary>What an item warns by over the last ten minutes, a value a second, oldest first; null for a gap.</summary>
    Task<IReadOnlyList<double?>> History(string id);

    /// <summary>Every text of the window's language, keyed "Enum.Member".</summary>
    Task<IReadOnlyDictionary<string, string>> Texts();

    Task<IReadOnlyList<MonitorView>> Monitors();

    /// <summary>
    /// Where each overlay shows on the desktop, in Windows' pixels, as its own window places it with its settings now, and
    /// whether beside its taskbar for want of room on it: null for one hidden or with no monitor to show on; then each copy of a
    /// mirror, after the overlays.
    /// </summary>
    Task<IReadOnlyList<OverlayPlace?>> Places();

    /// <summary>An error the page threw and did not handle, with its stack, which goes to thermi's log.</summary>
    Task Report(string error);

    /// <summary>The saved looks by their names.</summary>
    Task<IReadOnlyDictionary<string, StyleConfig>> Looks();

    /// <summary>The look each overlay wears, as its tiles check it, or null for none once it was changed in any way.</summary>
    Task<IReadOnlyList<WornLook?>> Worn();

    Task<string?> SaveLook(int overlay, string name);

    Task<string?> RenameLook(string name, string to);

    Task<string?> DeleteLook(string name);

    Task ExportLook(int overlay);

    /// <summary>Exports a saved look by its name, from its "…", whichever overlay wears it.</summary>
    Task ExportSavedLook(string name);

    /// <summary>
    /// Has the overlay wear a look file's text, dropped or pasted, or with none the file picked in Windows' dialog, as one
    /// undo step: null when it was worn or no file was picked, else the refusal's key.
    /// </summary>
    Task<string?> ImportLook(int overlay, string? text);

    /// <summary>
    /// The catalog: every sensor the service reads freshly, grouped by device, filtered by the words of
    /// <paramref name="search"/> and by <paramref name="kinds"/>, any when empty; and unless <paramref name="all"/>, without
    /// those nobody would add, which it counts.
    /// </summary>
    Task<CatalogView> Catalog(string search, IReadOnlyList<SensorKind> kinds, bool all);

    /// <summary>
    /// The window's search over a list the page already has, as a dropdown's choices: those every word of
    /// <paramref name="query"/> finds, best first, each with what matched, as the catalog finds its sensors.
    /// </summary>
    Task<IReadOnlyList<Found>> Search(string query, IReadOnlyList<Findable> among);

    Task FindCpuFan();

    /// <summary>Stops a run, or once it is done, puts its result away.</summary>
    Task CancelFind();

    Task<FinderView> Finder();

    /// <summary>Installs thermi's driver behind Windows' prompt, and says how it ended.</summary>
    Task<DriverInstall> InstallDriver();

    /// <summary>Starts the sensor service behind Windows' prompt: false when the prompt was refused.</summary>
    Task<bool> StartService();

    /// <summary>
    /// The GNOME Shell extension's fix the status offers: installed from extensions.gnome.org behind GNOME's own prompt, or
    /// turned on; false when it was refused or failed, or where no fix is offered.
    /// </summary>
    Task<bool> InstallExtension();

    /// <summary>Takes one of a Mac's fixes; failed where it is not offered.</summary>
    Task<FixAnswer> Fix(HostFix fix);

    /// <summary>Starts the overlay: false when it did not start, which the page then says.</summary>
    Task<bool> StartOverlay();

    /// <summary>Moves, maximizes, minimizes or closes the window from the page's own caption, where the OS draws none.</summary>
    Task Caption(CaptionAction action);

    /// <summary>Keeps the broken settings file beside it and writes the last settings read well.</summary>
    Task Restore();

    Task<bool> StartWithWindows();

    Task SetStartWithWindows(bool on);

    /// <summary>Whether another program holds the combination as its hotkey.</summary>
    Task<bool> HotkeyHeld(string combination);

    /// <summary>Lets the overlay's hotkeys rest while a hotkey box listens, so the keys reach the page.</summary>
    Task RestHotkeys(bool rest);

    /// <summary>The overlay the page edits, its selected item and the item pointed at, each or null, which the real overlay marks.</summary>
    Task Editing(int? overlay, string? selected, string? pointed);

    /// <summary>
    /// What the window was opened on, an overlay and maybe its item, or null for neither; asked once by the page as it
    /// starts, since a <see cref="Picked"/> raised before it listens never reaches it.
    /// </summary>
    Task<DesktopPickEventArgs?> Start();
}

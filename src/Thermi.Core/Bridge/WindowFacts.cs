using System.Globalization;
using System.Text.Json.Serialization;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;

namespace Thermi.Core.Bridge;

/// <summary>
/// What the window shows beside the settings, as C# decides it at each change: whether the overlay runs, which without it
/// leaves changes in the window and hotkeys idle; whether a CPU reading points to the missing driver; the hotkeys offered
/// and those the overlay could not register; and while the file cannot be used, where and why, worded.
/// </summary>
public sealed record WindowStatus(
    bool Overlay,
    bool Driver,
    IReadOnlyList<HotkeyRole> Hotkeys,
    IReadOnlyList<HotkeyRole> Failed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Problem)
{
    /// <summary>Whether the hotkeys of <see cref="Failed"/> failed as the desktop took none, no other program holding them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool HotkeysRefused { get; init; }

    /// <summary>Whether Windows' taskbar is light, which a look's "Match taskbar" pills take in the window as on the overlay.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool LightTaskbar { get; init; }

    /// <summary>
    /// Whether this is a per-user install reading the user's own host, whose driver comes with thermi installed for everyone,
    /// behind one prompt; once the service is read, the fix is the machine's again (docs/adr/0016-admin-on-demand.md).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool ForEveryone { get; init; }

    /// <summary>The OS the window shows on, whose words its start at sign-in takes.</summary>
    public HostOs Os { get; init; }

    /// <summary>
    /// Whether starting the stopped sensor service asks Windows for administrator rights, which its button's shield says:
    /// a per-user install starts the user's own host with no prompt, and a Mac's launchd starts the person's own agent with
    /// none. Linux's polkit asks in its own words, with no shield of Windows'.
    /// </summary>
    public bool StartElevates => Os == HostOs.Windows && !ForEveryone;

    /// <summary>The desktop's accent as <c>#rrggbb</c>, which the page's accent takes, or null for the page's own.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Accent { get; init; }

    /// <summary>The GNOME Shell extension's fix offered, as <see cref="HostDesktop.ExtensionFix"/> decides it, or null for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public ExtensionState? Extension { get; init; }

    /// <summary>
    /// Whether the desktop is in high contrast, where the page takes the system's colors: Windows forces them on the page
    /// itself, and a host whose web view cannot, as Linux's WebKitGTK, says it here.
    /// </summary>
    public bool Contrast { get; init; }

    /// <summary>The bar an overlay snaps onto as onto the taskbar, which the texts that name it say in its words.</summary>
    public DesktopBar Bar { get; init; }

    /// <summary>The caption buttons the page draws, as <see cref="HostDesktop.Caption"/> says, or null where the OS draws them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public WindowCaption? Caption { get; init; }

    /// <summary>Whether a shell finds <c>thermi-cli</c>: off the PATH, a Mac's window offers <see cref="HostFix.AddCliToPath"/>.</summary>
    public bool CliOnPath { get; init; } = true;

    /// <summary>Whether thermi may show its notifications: declined, a Mac's window offers <see cref="HostFix.TurnNoticesOn"/>.</summary>
    public NoticeState Notices { get; init; }

    /// <summary>Whether About would offer Restart to update now, which the title bar then offers too.</summary>
    public bool Restart { get; init; }
}

/// <summary>The steps Undo and Redo would take, worded as "Critical 84 → 85 °C", or null when there is none.</summary>
public sealed record UndoSteps(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Undo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Redo);

/// <summary>A language thermi ships: its code, as the settings file writes it, and its name in itself, like "Español".</summary>
public sealed record Language(string Code, string Name);

/// <summary>
/// <see cref="Restart"/>: About offers to switch to the version ready now; <see cref="Repository"/>: the system's package
/// manager brings the updates, from the repository thermi's package added, which the welcome says; <see cref="Release"/>:
/// the line tells of a newer release, and opens its page; <see cref="AutoUpdates"/>: General's switch and channel, null
/// where the host reads none, whose rows General leaves out.
/// </summary>
public sealed record About(
    string Version,
    IReadOnlyList<Language> Languages,
    string Windows,
    string Updates,
    bool Restart,
    bool Repository,
    bool Release,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AutoUpdates? AutoUpdates);

/// <summary>
/// General's "Automatic updates" and "Update channel": why the switch cannot change, null where it can; whether it holds
/// only the notice of a new version, whose dialog says so; and the channel's row, null where it is not shown.
/// </summary>
public sealed record AutoUpdates(
    bool On,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] UpdatesLock? Lock,
    bool NoticeOnly,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] UpdatesChannel? Channel)
{
    public static AutoUpdates Of(UpdatesSwitch updates) => new(updates.On, updates.Lock, updates.NoticeOnly, updates.Channel);
}

/// <summary>
/// How a change of the switch or the channel ended: made; cancelled at the OS's prompt; refused, by the prompt or by an
/// administrator's policy, which asks none; failed, which the window says until the next change; or, on Linux, not asked
/// at all, as no polkit agent runs in the session to ask for the password.
/// </summary>
public enum UpdatesChange
{
    Done,
    Cancelled,
    Refused,
    Failed,
    NoAgent,
}

/// <summary>What an undo or a redo changed back: the toast's words, and the item, or else the overlay, to show.</summary>
public sealed record Undone(
    string Said,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Item,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Overlay);

/// <summary>
/// How "Install driver" ended: installed and reading, not installed (the prompt refused, or the install failed), or
/// installed but loaded only once Windows restarts.
/// </summary>
public enum DriverInstall
{
    Installed,
    NotInstalled,
    RestartWindows,

    /// <summary>Windows' prompt was refused: nothing changed, and the fix is offered again.</summary>
    Refused,
}

/// <summary>What "Open in editor", the agents' log link and About's links open, outside the window.</summary>
public enum Opened
{
    SettingsFile,
    AgentsLog,
    Source,
    Report,
    Notices,

    /// <summary>The page of the newer release About tells of.</summary>
    Release,
}

/// <summary>The window's status, its undo steps, About and an undo's outcome, as the page reads them.</summary>
public static class WindowFacts
{
    /// <param name="config">The settings the window shows.</param>
    /// <param name="service">Whether the sensor service runs.</param>
    /// <param name="snapshot">What it read last, or null before its first reading.</param>
    /// <param name="lookSaved">Whether any look is saved, which the next-look hotkey needs.</param>
    /// <param name="hotkeyStatus">The overlay's answer about its hotkeys, or null when no overlay answered.</param>
    /// <param name="problem">Why the settings file cannot be used, or null.</param>
    /// <param name="format">The window's texts and number format.</param>
    public static WindowStatus Status(
        ThermiConfig config,
        ServiceState service,
        Snapshot? snapshot,
        bool lookSaved,
        long? hotkeyStatus,
        ConfigProblem? problem,
        ValueFormat format)
    {
        var failures = hotkeyStatus is { } status ? Core.Hotkeys.Trusted(status, config.Hotkeys) ?? HotkeyFailures.None : HotkeyFailures.None;
        var driver = service != ServiceState.Stopped && snapshot is not null && SensorMap.DriverMayBeMissing(snapshot);
        // A desktop that took none fails every hotkey set.
        var refused = failures.HasFlag(HotkeyFailures.DesktopRefused);
        bool Failed(HotkeyRole role)
        {
            return refused ? Core.Hotkeys.Of(config.Hotkeys, role) is not null : failures.HasFlag(Core.Hotkeys.FailureOf(role));
        }

        return new WindowStatus(
            hotkeyStatus is not null,
            driver,
            Core.Hotkeys.Offered(config, lookSaved),
            [.. Enum.GetValues<HotkeyRole>().Where(Failed)],
            problem?.Detail(format.Texts, format.Numbers) is { Length: > 0 } detail ? detail : null)
        {
            HotkeysRefused = refused,
        };
    }

    public static UndoSteps Steps(StepName? undo, StepName? redo, ValueFormat format) =>
        new(undo is null ? null : StepTexts.Of(undo, format), redo is null ? null : StepTexts.Of(redo, format));

    public static About About(string version, CultureInfo windows, UpdateLine updates, UpdatesSwitch? auto, ValueFormat format, TimeZoneInfo zone) =>
        new(
            version,
            [.. Texts.Languages.Select(code => new Language(code, Texts.Of(code).Of(UiText.LanguageName)))],
            Texts.For(null, windows).Of(UiText.LanguageName),
            UpdateStatus.Say(updates, format.Texts, format.Numbers, zone),
            updates.Restart,
            updates.Repository,
            updates.Kind == UpdateLineKind.Released,
            auto is null ? null : AutoUpdates.Of(auto));

    /// <summary>
    /// What a step taken back as <paramref name="step"/>, or made again on a <paramref name="redo"/>, changed from
    /// <paramref name="before"/> to <paramref name="after"/>: the first item it changed that is still there, else the
    /// first overlay it changed; neither for a choice of the welcome, which leaves the selection where it was.
    /// </summary>
    public static Undone UndoneOf(StepName step, ThermiConfig before, ThermiConfig after, ValueFormat format, bool redo = false)
    {
        // A choice of the welcome changed the whole overlay, which no one row stands for: the selection stays.
        if (step.Field == ChangedField.Preset)
        {
            return new Undone(redo ? StepTexts.Redone(step, format) : StepTexts.Undone(step, format), null, null);
        }

        var was = before.Overlays.SelectMany(overlay => overlay.Items).ToDictionary(item => item.Id, StringComparer.Ordinal);
        var item = after.Overlays.SelectMany(overlay => overlay.Items)
            .FirstOrDefault(each => !was.TryGetValue(each.Id, out var old) || !Equals(old, each))?.Id;
        var overlay = Enumerable.Range(0, after.Overlays.Count)
            .Where(at => at >= before.Overlays.Count || !Equals(before.Overlays[at], after.Overlays[at]))
            .Cast<int?>()
            .FirstOrDefault();
        return new Undone(redo ? StepTexts.Redone(step, format) : StepTexts.Undone(step, format), item, item is null ? overlay : null);
    }
}

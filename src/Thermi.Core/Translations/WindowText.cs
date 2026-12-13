namespace Thermi.Core.Translations;

/// <summary>The settings window's Settings page, its bars, the broken file's page, its toasts and its Undo and Redo.</summary>
[Translated]
public enum WindowText
{
    /// <summary>The Settings page's second heading, beside General.</summary>
    AboutSection,

    HotkeysField,

    /// <summary>Under Hotkeys: how many are set, and where they work.</summary>
    HotkeysSet,
    HotkeysOff,

    /// <summary>Linux's words for <see cref="HotkeysSet"/> and <see cref="HotkeysOff"/>.</summary>
    HotkeysSetOnLinux,
    HotkeysOffOnLinux,

    /// <summary>The four hotkeys' rows, each named by what it does.</summary>
    HotkeyToggle,
    HotkeyNextLook,
    HotkeyClickThrough,
    HotkeyResetMinMax,

    /// <summary>Under a hotkey's row while it records the next combination.</summary>
    HotkeyCapturing,

    /// <summary>Under "Click-through on all overlays": the way out without a hotkey.</summary>
    ClickThroughHotkeyHint,

    /// <summary>The name of a hotkey's × button, with the hotkey's name.</summary>
    ClearHotkey,

    FileAndReset,
    SettingsFile,
    OpenInEditor,
    ResetKeeps,

    /// <summary>The button that asks before a reset.</summary>
    ResetAsk,
    ResetTitle,
    ResetBody,
    Reset,

    AboutThermi,
    AboutVersion,
    UpdatesNotUpdating,
    UpdatesFromSystem,
    UpdatesReleased,
    UpdatesTurnedOff,
    UpdatesOffAtInstall,
    UpdatesReady,
    UpdatesUnreached,
    UpdatesUpToDate,
    UpdatesNotChecked,
    UpdatesChecking,
    UpdatesCheckedNow,
    UpdatesBeta,

    /// <summary>A Mac's: the person may not replace the app, as when another account installed it.</summary>
    UpdatesCannotReplace,

    /// <summary>A version is in place of the one this process or its overlay runs, which the overlay switches to at a quiet moment.</summary>
    UpdatesInstalled,

    /// <summary>A Mac's words for <see cref="UpdatesInstalled"/>: its app is in place in a version this process is not.</summary>
    UpdatesInstalledOnMac,
    RestartToUpdate,

    /// <summary>General's switch, and its line: what it turns, where thermi installs its own versions.</summary>
    AutoUpdates,
    AutoUpdatesLine,

    /// <summary>Linux's words for <see cref="AutoUpdatesLine"/>: the system's updater brings thermi's versions, at its own next check.</summary>
    AutoUpdatesLineOnLinux,

    /// <summary>The switch's line where it holds only the notice of a new version, in a build that installs nothing.</summary>
    AutoUpdatesNotice,

    /// <summary>
    /// The switch's or the channel's line where it cannot change, one for each reason but a build that updates nothing,
    /// which <see cref="UpdatesNotUpdating"/> says.
    /// </summary>
    UpdatesLockPolicy,
    UpdatesLockNotOwner,
    UpdatesLockAur,
    UpdatesLockNoRepository,
    UpdatesLockSwitchOff,

    /// <summary>
    /// The line under the switch or the channel after the OS's prompt was cancelled or refused, or the change failed; or, on
    /// Linux, after no polkit agent ran to ask for the password.
    /// </summary>
    UpdatesChangeCancelled,
    UpdatesChangeRefused,
    UpdatesChangeFailed,
    UpdatesChangeNoAgent,

    /// <summary>The dialog before the switch turns off: what the person loses, how to update by hand, and its button.</summary>
    UpdatesOffTitle,
    UpdatesOffLoses,
    UpdatesOffByHand,

    /// <summary>A Mac's and Linux's words for <see cref="UpdatesOffByHand"/>.</summary>
    UpdatesOffByHandOnMac,
    UpdatesOffByHandOnLinux,

    /// <summary>The dialog's words where the switch holds only the notice of a new version.</summary>
    UpdatesOffNotice,
    UpdatesTurnOff,

    /// <summary>General's channel, its two choices and its line.</summary>
    UpdateChannel,
    ChannelStable,
    ChannelBeta,
    ChannelLine,

    /// <summary>The dialog before the channel moves to beta, and its button.</summary>
    BetaTitle,
    BetaBody,
    UseBeta,
    SourceCode,
    ReportProblem,
    ThirdPartyNotices,
    License,

    /// <summary>The bar while the sensor service is stopped: its title, the rest of its sentence, and its action.</summary>
    ServiceStopped,
    ServiceStoppedMore,
    StartIt,

    /// <summary>
    /// The GNOME Shell extension's bar, while it is missing, off, off with every extension, or of another version, and when
    /// GNOME did not fix it.
    /// </summary>
    ExtensionMissing,
    ExtensionMissingMore,
    InstallExtension,
    ExtensionDisabled,
    ExtensionDisabledMore,
    EnableExtension,
    ExtensionAllOff,
    ExtensionAllOffMore,
    ExtensionOtherVersion,
    ExtensionOtherVersionMore,
    ExtensionRefused,

    /// <summary>
    /// What the window shows alone while the Shell has not read the extension a package put in place, which only the next
    /// sign-in reads: its title, why, its button, which asks GNOME to sign out, and the one that closes the window instead.
    /// </summary>
    ExtensionNextSignIn,
    ExtensionNextSignInWhy,
    SignOut,
    SignOutLater,

    /// <summary>The overlay's bar, once its Start started nothing.</summary>
    OverlayNotStarted,

    /// <summary>The rest of its sentence instead, while another program holds the pipe the service would serve.</summary>
    PipeTaken,

    /// <summary>The bar while the service's readings are stale.</summary>
    ReadingsStale,
    ReadingsStaleMore,

    /// <summary>The driver's bar, in each of its states, and its dialog.</summary>
    DriverNeeded,
    DriverAsks,
    InstallDriver,
    InstallForEveryone,
    WhatIsThis,
    DriverInstalling,
    DriverInstalled,
    DriverReading,
    DriverRestart,
    DriverRestartMore,
    DriverRefused,
    DriverRefusedMore,
    TryAgain,
    DriverTitle,
    DriverReads,
    DriverInstallLead,
    DriverInstallText,
    DriverAntiCheatLead,
    DriverAntiCheat,

    /// <summary>The broken file's page, under the line and its reason.</summary>
    BrokenKeeps,

    /// <summary>The toast after a removal, with the name of what went.</summary>
    Removed,

    /// <summary>A toast's Undo.</summary>
    UndoLink,

    /// <summary>The toast after a look file is worn, with the look's name.</summary>
    LookApplied,

    /// <summary>Undo's and Redo's tooltips, with the step they take.</summary>
    UndoStep,
    RedoStep,

    /// <summary>The shortcut sheet's line for Ctrl+V.</summary>
    ShortcutPaste,

    /// <summary>The look file menu's entry that gives every overlay this one's whole look.</summary>
    CopyLookToAll,

    /// <summary>The applied-look toast's action that saves it under a name.</summary>
    SaveLook,

    /// <summary>The message box that shows in place of the window where WebView2's runtime is missing: its title, and what to do, asked as Yes or No.</summary>
    WebViewMissingTitle,
    WebViewMissing,

    /// <summary>The message box that shows, under the same title, where WebView2's library, shipped with thermi, did not load.</summary>
    WebViewRefused,

    /// <summary>The message box that shows where the window's page ended unexpectedly: its title, and that the window closes.</summary>
    PageEndedTitle,
    PageEnded,

    /// <summary>The caption buttons the page draws where the OS draws none, as Windows names its own.</summary>
    Minimize,
    Maximize,

    /// <summary>The maximize button of a maximized window, which brings it back to its size.</summary>
    RestoreDown,

    /// <summary>Linux's words for the theme that follows Windows.</summary>
    ThemeFromSystem,

    /// <summary>Linux's words for a paste or drop Windows would not hand over.</summary>
    PasteFailedOnLinux,

    /// <summary>Linux's words for a hotkey with Win, the key Linux calls Super.</summary>
    HotkeyWithSuper,

    /// <summary>Linux's words for a combination Windows keeps for itself.</summary>
    HotkeyKeptByDesktop,

    /// <summary>The welcome on thermi's first start: its question, and its button that keeps Standard.</summary>
    WelcomeTitle,
    WelcomeSkip,

    /// <summary>The welcome's line on Linux, where the system's packages bring thermi's updates from its own repository.</summary>
    WelcomeUpdates,

    /// <summary>The tips after the welcome, a bubble each, the last naming the keys that undo, as "Ctrl+Z" or "⌘Z".</summary>
    TipDrag,
    TipOpen,
    TipUndo,

    /// <summary>Which tip of how many shows, as "1 of 3".</summary>
    TipStep,
    TipNext,
    TipDone,
    TipsSkip,

    /// <summary>About's button that shows the tips again from the first.</summary>
    ShowTipsAgain,

    /// <summary>
    /// An overlay's menu entry that offers the welcome's choices again, the dialog's title, and its line that says what a
    /// choice replaces.
    /// </summary>
    PresetsMenu,
    PresetsTitle,
    PresetsReplace,

    /// <summary>The Settings page's History card: its switch, and what the history keeps, under it.</summary>
    HistoryField,
    HistoryKeeps,

    /// <summary>How much of the disk the history's files take now, in MB in the blank.</summary>
    HistoryTakes,

    /// <summary>The card's button that clears the history, and the dialog it opens: its title, its words and its button.</summary>
    ClearHistory,
    ClearHistoryTitle,
    ClearHistoryBody,
    ClearHistoryButton,

    /// <summary>What the card says when another thermi held the history while it was cleared, and nothing was.</summary>
    HistoryNotCleared,

    /// <summary>What the card says when the history's folder or files refused the clear, and nothing was deleted.</summary>
    HistoryClearFailed,

    /// <summary>What the window says when the CSV file an item's chart exports to refused the write, as one another program holds.</summary>
    HistoryExportFailed,

    /// <summary>The name of an FPS item's list of the games played, and what it says with none: the history off, or none yet.</summary>
    GamesPlayed,
    GamesOff,
    GamesNone,

    /// <summary>A game's line in it: when it started, how long it was played, its average FPS and its 1 % low, in the blanks.</summary>
    GameSummary,

    GameLongestFrame,

    /// <summary>Stands for a longest frame at <see cref="Frames.FrameTally.LongestFrame"/>, its cap, which is a second or more.</summary>
    FrameASecondOrMore,

    GameCpuTemperature,
    GameGpuTemperature,
    GameCpuPower,
    GameGpuPower,

    /// <summary>The window's menu bar on a Mac: its app menu's Quit, which closes the window alone.</summary>
    QuitWindow,

    /// <summary>Its Edit menu and the entries a text field of the page takes, as every Mac app's.</summary>
    EditMenu,
    Cut,
    Copy,
    Paste,
    SelectAll,

    /// <summary>Its Window menu, which minimizes, zooms and closes the window, and where macOS adds its own entries.</summary>
    WindowMenu,
    Zoom,

    /// <summary>The Mac's words for the theme that follows Windows.</summary>
    ThemeFromMac,

    /// <summary>The Mac's words for <see cref="HotkeysSet"/> and <see cref="HotkeysOff"/>.</summary>
    HotkeysSetOnMac,

    HotkeysOffOnMac,

    /// <summary>The Mac's words for a paste or drop Windows would not hand over.</summary>
    PasteFailedOnMac,

    /// <summary>The Mac's words for a combination Windows keeps for itself.</summary>
    HotkeyKeptByMac,

    /// <summary>The Mac's words for the texts that name Ctrl+Z and Ctrl+Y, where ⌘Z undoes and ⇧⌘Z redoes.</summary>
    UndoOnMac,

    RedoOnMac,

    UndoStepOnMac,

    RedoStepOnMac,

    OverlayDeletedOnMac,

    /// <summary>The Mac's fix for a shell that does not find thermi-cli: linked into /usr/local/bin behind macOS's prompt.</summary>
    CliOffPath,

    CliOffPathMore,

    AddCliToPath,

    CliRefused,

    CliRefusedMore,

    /// <summary>Why thermi-cli is not on the PATH when macOS could not link it, which no prompt's answer changes.</summary>
    CliFailedMore,

    /// <summary>The Mac's fix for thermi's notifications the person declined: their switch in System Settings.</summary>
    NoticesOff,

    NoticesOffMore,

    TurnNoticesOn,
}

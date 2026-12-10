namespace Thermi.Core.Translations;

/// <summary>The texts that are no reason, state or name of something else.</summary>
[Translated]
public enum UiText
{
    ClickThrough,

    LockPosition,
    Exit,

    /// <summary>"Overlay" and its number, counted from 1.</summary>
    OverlayName,

    /// <summary>An overlay's name, then where it sits.</summary>
    OverlayPlace,

    Catalog,
    CatalogSearch,
    Auto,
    AddItem,
    Combine,
    Cancel,

    /// <summary>The window's offer when no overlay runs, before the button that starts it.</summary>
    OverlayNotRunning,

    StartOverlay,
    GeneralTab,

    /// <summary>The title bar's undo button, with its keys.</summary>
    Undo,

    Redo,

    /// <summary>The name Narrator reads for the stage's items, as a list.</summary>
    StageItems,

    SensorField,

    LabelField,

    /// <summary>The reading an item's lines judge and its graph draws, among its options.</summary>
    WarnByField,

    /// <summary>Warn by's first choice for an item lines cannot judge by its own reading, as the RAM in use.</summary>
    WarnByOff,

    WarnByOwn,

    /// <summary>A fan item warned by its own speed, as it can be by its duty.</summary>
    WarnBySpeed,

    /// <summary>Under a chart whose lines, not the defaults, were reached for most of its ten minutes.</summary>
    FiresMostly,

    OwnPill,

    OwnTrayIcon,

    MoreOptions,

    WarningFrom,

    CriticalFrom,

    ResetThreshold,

    /// <summary>The item's own value color, among its options.</summary>
    ValueColor,

    /// <summary>Gives the item's value the style's color back.</summary>
    StyleColor,

    /// <summary>The value color's button while the value wears the style's color.</summary>
    StyleColorShown,

    /// <summary>The button of the Combine row, which opens the sensors to combine.</summary>
    CombineChoose,

    CatalogLive,

    Close,

    FindingCpuFan,

    /// <summary>The name Narrator reads for the map of the monitors.</summary>
    MonitorMap,

    SizeField,

    /// <summary>Under Size, for an overlay on a horizontal taskbar, which it never outgrows whatever the size says.</summary>
    SizeOnTaskbar,

    /// <summary>Under Size, for an overlay that would not fit its display at its size, which shows it smaller.</summary>
    SizeFitsDisplay,

    StartWithWindows,

    /// <summary>Linux's words for <see cref="StartWithWindows"/>, which starts with the person's graphical session.</summary>
    StartAtSignIn,

    ResetToDefaults,

    LookField,

    LayoutField,

    UnitsField,

    DirectionField,

    LabelsField,

    ValuesField,

    /// <summary>The pills' background opacity.</summary>
    BackgroundField,

    TextColorsField,

    MeterColorsField,

    /// <summary>Gives the meter's three colors back their defaults.</summary>
    ResetColors,

    RenameStyle,

    DeleteStyle,

    ExportStyle,

    ImportStyle,

    StyleNameField,

    Save,

    SaveAsMyStyle,

    /// <summary>The kind of file the file pickers show.</summary>
    StyleFiles,

    LanguageField,

    /// <summary>This language's own name, as its speakers write it.</summary>
    LanguageName,

    /// <summary>This language's BCP 47 tag, which the page declares so Narrator reads it in its voice.</summary>
    LanguageTag,

    /// <summary>The choice that follows Windows, with the language that gives now.</summary>
    LanguageFromWindows,

    /// <summary>Linux's words for <see cref="LanguageFromWindows"/>.</summary>
    LanguageFromSystem,

    TemperatureField,

    ThemeField,

    DuplicateOverlay,

    StatField,
    SmoothField,

    /// <summary>Smoothing over a number of seconds.</summary>
    SmoothSeconds,
    DecimalsField,
    OffsetField,
    /// <summary>What an item or an overlay draws beside a value: nothing, bars or a line.</summary>
    GraphField,

    /// <summary>An item's Graph choice that draws what its overlay's says.</summary>
    GraphLikeOverlay,

    /// <summary>Under the overlay's Graph, which each item can override.</summary>
    GraphHint,
    AlertOnly,
    AlertOnlyNeedsWarnBy,

    /// <summary>A network or a drive speed's switch to show it in bits per second, and what it keeps.</summary>
    Bits,
    BitsHint,

    /// <summary>A ping item's box for the host every ping item pings, and what an empty one pings.</summary>
    PingHost,
    PingHostHint,

    FpsOnlyWhilePlaying,
    FpsOnlyWhilePlayingHint,

    FpsApps,
    FpsAppsHint,
    FpsAppName,
    FpsAppRunning,
    FpsAppGame,
    FpsAppRemove,
    CombineField,

    /// <summary>The Combine dialog's button, which makes the item read the sensors checked in place of its own.</summary>
    CombineUse,

    /// <summary>A combined item's Sensor box: how it combines, as "Highest", then its sensors' names.</summary>
    SensorCombined,

    HideThisOverlay,
    ShowThisOverlay,
    DeleteThisOverlay,

    MoveToDisplay,
    MergeInto,

    Delete,

    RestoreSettings,

    /// <summary>What the page shows instead of itself when it failed to draw, with <see cref="Reload"/>.</summary>
    SomethingWentWrong,

    Reload,

    /// <summary>The gear at the end of the window's title row that opens Settings, and the heading of its page.</summary>
    SettingsPage,

    /// <summary>The window's first tab, whose page is the list of overlays beside the selected one's page.</summary>
    OverlaysPage,

    /// <summary>What a screen reader calls the title row's tabs.</summary>
    Pages,

    /// <summary>The sheet of the window's shortcuts, and its title.</summary>
    KeyboardShortcuts,

    /// <summary>The name of the title row's "…" button.</summary>
    MoreActions,

    /// <summary>The name of the title row's button that opens the folded list of overlays.</summary>
    ShowList,

    NotifyMe,

    /// <summary>The name of a color box's hex field.</summary>
    HexColor,

    /// <summary>The name of an item's chart: the item's name.</summary>
    ChartOf,

    AddWarningLine,
    AddCriticalLine,

    /// <summary>What the chart's place says while the sensor service is stopped.</summary>
    ChartSensorsStopped,

    /// <summary>What the chart's place says for a CPU sensor that needs the driver.</summary>
    ChartNeedsDriver,

    /// <summary>What the chart's place says when its sensor has not read yet.</summary>
    ChartNoReadings,

    /// <summary>The name of the chart's "…" button.</summary>
    ChartActions,

    /// <summary>The chart's axis at its end, a point of the chart at this second, and the word before the latest reading in its pill.</summary>
    ChartNow,

    /// <summary>The name of an item's chart on a span of the history: the item's name.</summary>
    ChartSpanOf,

    /// <summary>The name of the chart's choice of the span it shows.</summary>
    ChartSpans,

    /// <summary>What the chart's place says on a span of the history while the history is off and holds nothing there.</summary>
    ChartHistoryOff,

    /// <summary>What the chart's place says on a span the history holds nothing of.</summary>
    ChartNothingRecorded,

    /// <summary>The chart's button that goes back from a zoom to the span chosen.</summary>
    ZoomOut,

    /// <summary>The chart's button that writes the span it shows to a CSV file.</summary>
    ExportSpan,

    /// <summary>The kind of file the CSV export's dialog saves.</summary>
    CsvFiles,

    MoveToNewOverlay,

    /// <summary>A row menu's entry that moves the item to another overlay: the overlay's name.</summary>
    MoveToOverlay,

    Rename,
    EditPillLabel,
    Remove,
    Collapse,
    Expand,
    NewOverlay,

    /// <summary>A pill, named by its label.</summary>
    PillName,

    /// <summary>A pill's row in the list: its label and how many items it holds, more than one.</summary>
    PillItems,

    /// <summary>A pill's row in the list holding one item: its label.</summary>
    PillOneItem,

    /// <summary>An overlay's row: its name and how many items it holds, more than one.</summary>
    OverlayItems,

    /// <summary>An overlay's row: its name, holding one item.</summary>
    OverlayOneItem,

    /// <summary>A hidden overlay's mark in the list and on the map, the only places it shows while it is hidden.</summary>
    OverlayHidden,

    /// <summary>A fan item's mark in the list while this PC reports no sensor for it, so the overlay leaves it out.</summary>
    UnreportedFans,

    /// <summary>Any other item's mark in the list while this PC reports no sensor for it.</summary>
    Unreported,

    /// <summary>What Narrator hears once an item moved: its name, its place and count in its pill, and the pill's label.</summary>
    ItemMoved,

    /// <summary>What Narrator hears once a pill moved: its label, and its place and count among its overlay's pills.</summary>
    PillMoved,

    /// <summary>The Sensor dropdown's filter: how many sensors it lists.</summary>
    FilterSensors,

    /// <summary>Auto, then what it follows now, a sensor or a device.</summary>
    AutoFollows,

    /// <summary>A sensor's name, then its device's.</summary>
    SensorOn,

    /// <summary>What More options holds, under its name.</summary>
    MoreOptionsHint,

    /// <summary>The shortcut sheet's line for Ctrl+F.</summary>
    ShortcutFind,

    /// <summary>The shortcut sheet's line for Ctrl+N.</summary>
    ShortcutAdd,

    /// <summary>The shortcut sheet's line for Ctrl+Z and Ctrl+Y.</summary>
    ShortcutUndo,

    /// <summary>The shortcut sheet's line for Ctrl+,.</summary>
    ShortcutSettings,

    /// <summary>The shortcut sheet's line for F1.</summary>
    ShortcutSheet,

    /// <summary>The shortcut sheet's line for F2.</summary>
    ShortcutRename,

    /// <summary>The shortcut sheet's line for Alt+Up and Alt+Down.</summary>
    ShortcutMove,

    /// <summary>The shortcut sheet's line for Delete.</summary>
    ShortcutRemove,

    /// <summary>The shortcut sheet's line for Shift+F10.</summary>
    ShortcutMenu,

    /// <summary>The app's name beside its mark in the title row.</summary>
    AppName,

    /// <summary>What Smoothing does, under its name.</summary>
    SmoothHint,

    /// <summary>What Only on alert does, under its name.</summary>
    AlertOnlyHint,

    /// <summary>The Mac's words for <see cref="StartWithWindows"/>, as its own Login Items name it.</summary>
    OpenAtLogin,

    /// <summary>The Mac's words for <see cref="LanguageFromWindows"/>.</summary>
    LanguageFromMac,

    /// <summary>What Narrator calls the spinner of a page whose first answer has not come yet.</summary>
    Loading,

    /// <summary>Under that spinner, once a few seconds passed with no answer.</summary>
    StillLoading,

    /// <summary>In that spinner's place, where the answer never came.</summary>
    NotLoaded,
}

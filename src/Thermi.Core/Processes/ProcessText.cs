using Thermi.Core.Translations;

namespace Thermi.Core.Processes;

/// <summary>The texts of the busiest processes' page in the settings window.</summary>
[Translated]
public enum ProcessText
{
    /// <summary>The busiest processes' page's title.</summary>
    ProcessesPage,

    /// <summary>The busiest processes' tab in the window's title row.</summary>
    ProcessesTab,

    /// <summary>What the busiest processes' page shows, under its title.</summary>
    ProcessesHint,

    /// <summary>The busiest's column of the programs' names.</summary>
    ProcessName,

    /// <summary>The busiest's column of each program's share of the CPU.</summary>
    ProcessCpu,

    /// <summary>The busiest's column of each program's memory.</summary>
    ProcessMemory,

    /// <summary>The busiest's column of how many processes each program runs.</summary>
    ProcessCount,

    /// <summary>A busy program's button that ends it, after its dialog asks.</summary>
    EndProgram,

    /// <summary>What a screen reader says of that button: {0} is the program.</summary>
    EndProgramLabel,

    /// <summary>The dialog that asks before an end: {0} is the program.</summary>
    EndProgramTitle,

    /// <summary>That dialog's text: {0} is the program.</summary>
    EndProgramText,

    /// <summary>Said once a program ended: {0} is the program.</summary>
    Ended,

    /// <summary>Said when an end left some of a program's processes running: {0} is how many, {1} the program.</summary>
    EndNotAll,

    /// <summary>Said when the program to end is no longer listed: {0} is the program.</summary>
    EndGone,

    /// <summary>Under the busiest, where only the person's own processes are read, as on a Mac.</summary>
    ProcessesOwnOnly,

    /// <summary>Under the busiest, where thermi runs as administrator or root, which ends nothing.</summary>
    ProcessesRaised,

    /// <summary>The busiest's page where this OS's processes are not listed yet.</summary>
    ProcessesNone,

    /// <summary>The name of the button that shows or hides each process of a shell the busiest joined in one row.</summary>
    ProcessesExpand,

    /// <summary>The button that ends each process of a shell the busiest joined in one row.</summary>
    EndAll,

    /// <summary>The name of <see cref="EndAll"/> for a screen reader, with the program.</summary>
    EndAllLabel,

    /// <summary>The title of the dialog that asks before <see cref="EndAll"/>.</summary>
    EndAllTitle,

    /// <summary>What <see cref="EndAll"/> does, with how many processes.</summary>
    EndAllText,

    /// <summary>The tab of the programs the person may end.</summary>
    ProcessesYours,

    /// <summary>The tab of the programs the person may not end, apart from theirs.</summary>
    ProcessesKept,

    /// <summary>Why the programs under <see cref="ProcessesKept"/> offer no End.</summary>
    ProcessesKeptHint,

    /// <summary>What thermi's settings window part says, as its web view's processes end with it.</summary>
    ThermiWindowCloses,
}

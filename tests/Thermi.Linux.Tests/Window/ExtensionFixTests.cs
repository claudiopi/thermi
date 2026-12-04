using Thermi.Core.Bridge;
using Thermi.Linux.Gnome;
using Thermi.Linux.Window;

namespace Thermi.Linux.Tests.Window;

/// <summary>The fix the window offers for a copy of thermi's extension the Shell read and left off.</summary>
public sealed class ExtensionFixTests
{
    // GNOME may call a copy it read starting while every extension is off, or thermi's, so no desktop's test can count on
    // one off: the person's settings say it never starts. One starting that nothing turned off comes up on its own.
    [Theory] // Rows: off and starting, each with every extension off and thermi's alone; and starting with nothing off.
    [InlineData(false, true, true, ExtensionState.AllOff)]
    [InlineData(false, true, false, ExtensionState.Disabled)]
    [InlineData(true, true, true, ExtensionState.AllOff)]
    [InlineData(true, true, false, ExtensionState.Disabled)]
    [InlineData(true, false, false, ExtensionState.Enabled)]
    public void ACopyReadAndOffIsTurnedOnUnlessEveryExtensionIsOff(bool starting, bool turnedOff, bool allOff, ExtensionState fix) =>
        Assert.Equal(
            fix, LinuxFixes.ExtensionFix(starting ? ShellExtensionState.Starting : ShellExtensionState.Off, nextSignInShows: false, turnedOff, allOff));
}

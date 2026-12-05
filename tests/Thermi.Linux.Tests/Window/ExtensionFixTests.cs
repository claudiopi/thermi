using Thermi.Core.Bridge;
using Thermi.Linux.Gnome;
using Thermi.Linux.Window;

namespace Thermi.Linux.Tests.Window;

/// <summary>The fix the window offers for a copy of thermi's extension the Shell read and left off.</summary>
public sealed class ExtensionFixTests
{
    // GNOME may leave a copy it read at sign-in in a state of its own while every extension is off, or thermi's, so no
    // desktop's test can count on one off: either is off, which the Shell's own switch turns on. A read copy the person's
    // settings turn on, as the overlay's first start does, the Shell turns on at once.
    [Theory] // Rows: off and read, each with every extension off and with thermi's alone; and read, turned on.
    [InlineData(false, true, false, ExtensionState.AllOff)]
    [InlineData(false, false, false, ExtensionState.Disabled)]
    [InlineData(true, true, false, ExtensionState.AllOff)]
    [InlineData(true, false, false, ExtensionState.Disabled)]
    [InlineData(true, false, true, ExtensionState.Enabled)]
    public void ACopyReadAndOffIsTurnedOnUnlessEveryExtensionIsOff(bool read, bool allOff, bool turnedOn, ExtensionState fix) =>
        Assert.Equal(
            fix, LinuxFixes.ExtensionFix(read ? ShellExtensionState.Read : ShellExtensionState.Off, nextSignInShows: false, allOff, turnedOn));

    // The Shell leaves a copy it read at sign-in and never turned on at 6, which only the person's settings or the Shell's
    // own switch move: it is read, never starting.
    [Theory] // Rows: read, on, turning on, and off.
    [InlineData(6.0, "Read")]
    [InlineData(1.0, "Starting")]
    [InlineData(8.0, "Starting")]
    [InlineData(2.0, "Off")]
    public void TheShellsNumberSaysWhereACopyStands(double shell, string state) => Assert.Equal(state, $"{ShellStates.Of(shell)}");
}

using Thermi.Core.Bridge;
using Thermi.Linux.Gnome;
using Thermi.Linux.Window;

namespace Thermi.Linux.Tests.Window;

/// <summary>The fix the window offers for a copy of thermi's extension the Shell read and left off.</summary>
public sealed class ExtensionFixTests
{
    // GNOME may leave a copy it read at sign-in in a state of its own while every extension is off, or thermi's, so no
    // desktop's test can count on one off: either is off, which the Shell's own switch turns on.
    [Theory] // Rows: off and read, each with every extension off and with thermi's alone.
    [InlineData(false, true, ExtensionState.AllOff)]
    [InlineData(false, false, ExtensionState.Disabled)]
    [InlineData(true, true, ExtensionState.AllOff)]
    [InlineData(true, false, ExtensionState.Disabled)]
    public void ACopyReadAndOffIsTurnedOnUnlessEveryExtensionIsOff(bool read, bool allOff, ExtensionState fix) =>
        Assert.Equal(fix, LinuxFixes.ExtensionFix(read ? ShellExtensionState.Read : ShellExtensionState.Off, nextSignInShows: false, allOff));
}

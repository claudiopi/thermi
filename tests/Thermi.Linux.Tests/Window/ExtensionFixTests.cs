using Thermi.Core.Bridge;
using Thermi.Linux.Gnome;
using Thermi.Linux.Window;

namespace Thermi.Linux.Tests.Window;

/// <summary>The fix the window offers for a copy of thermi's extension the Shell read and left off.</summary>
public sealed class ExtensionFixTests
{
    // GNOME may call a copy it read starting while every extension is off, so no desktop's test can count on one off.
    [Theory] // Rows: the person's switch of every extension off, and on.
    [InlineData(true, ExtensionState.AllOff)]
    [InlineData(false, ExtensionState.Disabled)]
    public void ACopyReadAndOffIsTurnedOnUnlessEveryExtensionIsOff(bool allOff, ExtensionState fix) =>
        Assert.Equal(fix, LinuxFixes.ExtensionFix(ShellExtensionState.Off, nextSignInShows: false, allOff));
}

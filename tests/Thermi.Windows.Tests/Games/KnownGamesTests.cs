using Microsoft.Extensions.Time.Testing;
using Microsoft.Win32;
using Thermi.Windows.Win32.Games;

namespace Thermi.Windows.Tests.Games;

/// <summary>Windows' own knowledge of which programs are games, from a store laid out as Xbox Game Bar keeps it.</summary>
public sealed class KnownGamesTests : IDisposable
{
    private readonly string _store = $@"Software\thermi-tests\GameConfigStore-{Guid.NewGuid():N}";

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_store, throwOnMissingSubKey: false);

    // A program the store holds as a game, matched without case, or one in a game library's folder, is a game; one the
    // store holds as no game, an entry with no program, or any other program is not, and neither is a process with no path.
    [Fact]
    public void WindowsKnowsAGameByGameBarAndItsLibrary()
    {
        Entry("1", 1, @"C:\Program Files (x86)\Zwift\ZwiftApp.exe");
        Entry("2", 2, @"C:\Program Files\Tools\NotAGame.exe");
        Entry("3", 1, null);
        var known = new KnownGames(new FakeTimeProvider(), _store);

        string?[] paths =
        [
            @"c:\program files (x86)\zwift\zwiftapp.exe",
            @"C:\Program Files (x86)\Steam\steamapps\common\Hades\Hades.exe",
            @"C:\Program Files\Epic Games\Fortnite\FortniteClient.exe",
            @"C:\Program Files\Tools\NotAGame.exe",
            @"C:\Program Files\mpv\mpv.exe",
            null,
        ];

        Assert.Equal([true, true, true, false, false, false], paths.Select(known.IsGame));
    }

    private void Entry(string name, int kind, string? path)
    {
        using var entry = Registry.CurrentUser.CreateSubKey($@"{_store}\{name}");
        entry.SetValue("Type", kind, RegistryValueKind.DWord);
        if (path is not null)
        {
            entry.SetValue("MatchedExeFullPath", path);
        }
    }
}

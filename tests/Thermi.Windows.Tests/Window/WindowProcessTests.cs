using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Windows.Ui;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Thermi.Windows.Tests.Window;

/// <summary>
/// <c>thermi settings</c> before its window shows: a second request, and a failure on the window's thread, with a mutex and
/// a settings file of the test's own.
/// </summary>
public sealed class WindowProcessTests : IDisposable
{
    private readonly SettingsFolder _folder = new();

    // Of the test's own, so a real window open meanwhile never counts.
    private readonly string _mutex = @"Local\thermi-test-window-" + Guid.NewGuid().ToString("N");

    public void Dispose() => _folder.Dispose();

    // A window that has just taken its mutex has no beacon yet: a second request keeps looking for it for 2 s, then gives up.
    [Fact]
    public async Task ARequestWhileAWindowOpensWaitsForItsBeacon()
    {
        _folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var raised = new List<int>();
        var waiting = new List<bool>();
        Task<int>? found = null;
        Task<int>? alone = null;

        using (MutexHolder.Holding(_mutex))
        {
            TestWindows.OnOwnDesktop(() =>
            {
                found = WindowProcess.RunAsync(2, Environment(), pseudo: false, _folder.Clock);
                _folder.Pass(TimeSpan.FromMilliseconds(500));
                waiting.Add(!found.IsCompleted);
                using (new SettingsBeacon(raised.Add, _folder.Log))
                {
                    _folder.RunOut(found);
                }

                alone = WindowProcess.RunAsync(1, Environment(), pseudo: false, _folder.Clock);
                _folder.Pass(TimeSpan.FromMilliseconds(1900));
                waiting.Add(!alone.IsCompleted);
                _folder.RunOut(alone);
            });
        }

        Assert.Equal([true, true], waiting);
        Assert.Equal(0, await found!);
        Assert.Equal([2], raised);
        Assert.Equal(1, await alone!);
    }

    // What fails on the window's own thread reaches the process's entry, which logs it, instead of ending the process
    // with nothing in the log: here, a mutex whose name Windows cannot make.
    [Fact]
    public void AFailureOnTheWindowsThreadReachesItsCaller()
    {
        _folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var environment = Environment() with { Mutex = @"Local\thermi-test\no-such-namespace" };

        var run = WindowProcess.RunAsync(1, environment, pseudo: false, _folder.Clock);
        _folder.RunOut(run);

        Assert.IsType<DirectoryNotFoundException>(run.Exception?.InnerException);
    }

    // Where WebView2's runtime is missing, or its library does not load, as Smart App Control refused one ReadyToRun had
    // rewritten, the window says so in a message box, instead of vanishing with nothing but a line in the log; answered, it
    // closes and the session ends without failing. The refused library is told before the window's mutex is taken, so the
    // overlay's updates never wait on the box.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutWebView2TheWindowSaysWhyAndCloses(bool refused)
    {
        var settings = await _folder.LoadedAsync();
        var empty = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(_folder.File)!, "no-runtime")).FullName;
        var environment = Environment() with { DataFolder = Path.GetDirectoryName(_folder.File)! };
        environment = refused
            ? environment with { LoadWebView = () => throw new FileLoadException(Blocked, "Microsoft.Web.WebView2.Core, Version=1.0.4370.26") }
            : environment with { BrowserFolder = empty };

        var told = false;
        bool? mutexFree = null;
        var ticks = 0;

        TestWindows.OnOwnDesktop(() =>
        {
            TIMERPROC answer = (_, _, _, _) =>
            {
                var box = PInvoke.FindWindowEx(HWND.Null, HWND.Null, "#32770", null);
                if (!box.IsNull && PInvoke.IsWindowVisible(box))
                {
                    // No, which closes the box with OK alone too, as a posted OK does not; asked each tick, as a box just shown may drop it.
                    mutexFree ??= MutexFree();
                    told = true;
                    PInvoke.PostMessage(box, TestPInvoke.WM_COMMAND, (nuint)MESSAGEBOX_RESULT.IDNO, 0);
                }
                else if (++ticks == GiveUp)
                {
                    // No box in 10 s: the window opened instead, and is closed, so the test fails rather than hangs.
                    PInvoke.PostMessage(PInvoke.FindWindowEx(HWND.Null, HWND.Null, "thermi-window", null), PInvoke.WM_CLOSE, 0, 0);
                }
            };
            var timer = PInvoke.SetTimer(HWND.Null, 0, 50, answer);
            Assert.True(WindowProcess.Open(new WindowStart(1, settings, Texts.English, environment, _folder.Clock), () => { }));
            TestPInvoke.KillTimer(HWND.Null, timer);
            GC.KeepAlive(answer);
        });

        Assert.True(told);
        Assert.Equal(refused, mutexFree);
        Assert.Single(_folder.Log.Entries, entry => entry.Error is not null && (entry.Error is FileLoadException) == refused);
    }

    // Ticks of 50 ms.
    private const int GiveUp = 200;

    // Asked from a thread of its own: the thread that holds a mutex takes it again.
    private bool MutexFree()
    {
        var free = false;
        var other = new Thread(() =>
        {
            using var mutex = WindowProcess.Hold(_mutex);
            free = mutex is not null;
            mutex?.ReleaseMutex();
        });
        other.Start();
        other.Join();
        return free;
    }

    // What Windows threw at the 12900K's thermi 0.9.1 as Smart App Control refused the library.
    private const string Blocked = "An Application Control policy has blocked this file. (0x800711C7)";

    private WindowEnvironment Environment() =>
        new(
            _mutex,
            _folder.File,
            Path.Combine(AppContext.BaseDirectory, "thermi-under-test.exe"),
            _folder.Log,
            _folder.Clock.GetUtcNow(),
            new TestFeed(),
            new StartWithWindows(@"Software\thermi-tests\Run", @"Software\thermi-tests\Approved", "thermi-under-test.exe"));
}

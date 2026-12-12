using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using Thermi.Cli.Commands;
using Thermi.Windows.Logging;
using Thermi.Windows.Updates;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Thermi.Windows.Commands;

/// <summary>
/// <c>thermi elevated &lt;verb&gt;</c>: one fix that needs administrator rights, behind one UAC prompt
/// (docs/adr/0010-driver-and-service-from-the-window.md), or a change of the updates switch or channel in a machine install.
/// </summary>
internal sealed record ElevatedRequest(string Verb) : IThermiRequest;

/// <summary>
/// What the elevated mode reaches, which tests replace: the sensor service, the driver's install, the install's choice of
/// updates, the fans' switch, and its log.
/// </summary>
internal sealed record ElevatedParts(IServiceManager Services, Func<IServiceManager, DriverParts> Driver)
{
    public ILogger Log { get; init; } = NullLogger.Instance;

    /// <summary>The hive whose <c>SOFTWARE\thermi</c> holds the machine's choice of updates, which tests replace with their own.</summary>
    public RegistryKey Machine { get; init; } = Registry.LocalMachine;

    public FanValues Fans { get; init; } = FanValues.Machine;

    public static ElevatedParts Windows(ILogger log) =>
        new(new WindowsServices(StartSensors.Service), services => DriverParts.Windows(services, log)) { Log = log };
}

/// <summary>What asking for a fix reaches, which tests replace: the UAC prompt for sc.exe, and the elevated service's state.</summary>
internal sealed record ElevatedAsk(Func<string, Task<int?>> Prompt, IServiceManager Service)
{
    public static ElevatedAsk Windows { get; } = Owned(HWND.Null);

    /// <summary>Windows' own, its prompt <paramref name="owner"/>'s, the window that asked.</summary>
    public static ElevatedAsk Owned(HWND owner) => new(verb => Elevated.PromptAsync(verb, owner), new WindowsServices(Elevated.Service));
}

/// <summary>
/// The elevated mode: each verb it knows is one fix, and its exit code the result. It takes its verb and nothing else, so
/// whoever starts it cannot steer it, and any other verb runs nothing. The thermi-elevated service runs it as SYSTEM.
/// </summary>
internal static class Elevated
{
    public const string Command = "elevated";

    /// <summary>The exit code of a verb the mode does not know, as of arguments that make no sense.</summary>
    public const int Unknown = 2;

    /// <summary>The service that runs the mode as SYSTEM, which only administrators may start.</summary>
    public const string Service = "thermi-elevated";

    public static readonly IReadOnlyList<string> Verbs = [StartSensors.Verb, InstallDriver.Verb, .. InstallChoice.Verbs, .. FanVerbs.All];

    /// <summary>How long a fix may take, past the service's own wait for the mode.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(6);

    private const int Cancelled = 1223;

    // sc.exe exits with the error of the start it asked for.
    private const int ServiceNotInstalled = 1060;
    private const int AlreadyRunning = 1056;

    public static async Task<int> RunAsync(string verb, ElevatedParts parts, TimeProvider time)
    {
        var code = await (verb switch
        {
            StartSensors.Verb => StartSensors.RunAsync(parts.Services, time),
            InstallDriver.Verb => InstallDriver.RunAsync(parts.Driver(parts.Services), time),
            InstallChoice.On or InstallChoice.Off or InstallChoice.Beta or InstallChoice.Stable => Task.FromResult(WriteChoice(verb, parts)),
            FanVerbs.On or FanVerbs.Off or FanVerbs.Calibrate or FanVerbs.Take or FanVerbs.GiveBack => Task.FromResult(FanVerbs.Run(verb, parts.Fans)),
            _ => Task.FromResult(Unknown),
        }).ConfigureAwait(false);
        parts.Log.ElevatedModeEnded(verb, code);
        return code;
    }

    private static int WriteChoice(string verb, ElevatedParts parts)
    {
        try
        {
            InstallChoice.Write(parts.Machine, verb);
            return 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            parts.Log.UpdatesNotChanged(verb, ex.Message);
            return StartSensors.Failed;
        }
    }

    /// <summary>
    /// Runs the mode's <paramref name="verb"/> behind one UAC prompt and waits for its exit code; null when the prompt was
    /// refused, which starts nothing. Starting it blocks until the prompt closes, so the caller runs it off its UI thread.
    /// </summary>
    public static Task<int?> AskAsync(string verb) => AskAsync(verb, ElevatedAsk.Windows, TimeProvider.System);

    /// <summary>As <see cref="AskAsync(string)"/>, its prompt <paramref name="owner"/>'s.</summary>
    public static Task<int?> AskAsync(string verb, HWND owner) => AskAsync(verb, ElevatedAsk.Owned(owner), TimeProvider.System);

    /// <summary>
    /// No code of thermi's is elevated from the user's environment, which any of their programs can set to load code
    /// into .NET before Main: the prompt is for Windows' sc.exe, which starts the <see cref="Service"/> with the verb, and
    /// the answer is the exit code the service stops with. A service not installed answers
    /// <see cref="StartSensors.Missing"/>, as an install is what it lacks. A service already running is another verb's
    /// run, whose end says nothing of a choice of updates, which then fails.
    /// </summary>
    internal static async Task<int?> AskAsync(string verb, ElevatedAsk ask, TimeProvider time)
    {
        if (!Verbs.Contains(verb, StringComparer.Ordinal))
        {
            throw new ArgumentOutOfRangeException(nameof(verb), verb, "The elevated mode does not know this verb.");
        }

        switch (await ask.Prompt(verb).ConfigureAwait(false))
        {
            case null:
                return null;
            case ServiceNotInstalled:
                return StartSensors.Missing;
            case AlreadyRunning when InstallChoice.Verbs.Contains(verb, StringComparer.Ordinal):
                return StartSensors.Failed;
            case 0 or AlreadyRunning:
                break;
            default:
                return StartSensors.Failed;
        }

        for (var start = time.GetTimestamp(); time.GetElapsedTime(start) < Wait; await Task.Delay(StartSensors.Poll, time).ConfigureAwait(false))
        {
            if (ask.Service.State() is ServiceRun.Stopped)
            {
                return ask.Service.ExitCode();
            }
        }

        return StartSensors.Failed;
    }

    /// <summary>
    /// Asks Windows, behind one UAC prompt, to start the <see cref="Service"/> with <paramref name="verb"/>: sc.exe's exit
    /// code, or null when the prompt was refused. The prompt is <paramref name="owner"/>'s, the window that asked, and may
    /// take the foreground, so it comes to the front over an overlay that never holds it instead of flashing on the taskbar.
    /// </summary>
    internal static async Task<int?> PromptAsync(string verb, HWND owner)
    {
        if (await LaunchOnStaAsync(verb, owner).ConfigureAwait(false) is not { } process)
        {
            return null;
        }

        try
        {
            await Task.Run(() => PInvoke.WaitForSingleObject(process, PInvoke.INFINITE)).ConfigureAwait(false);
            return ExitCode(process);
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    // ShellExecuteEx asks for COM in a single-threaded apartment, which no pool thread the caller may be on is, so it runs on
    // a thread of its own that is, as Process.Start runs it; that thread lives only until the prompt closes. Whatever fails
    // there goes back to the caller, which logs it as a failed fix, since an exception escaping that thread ends the process.
    private static Task<HANDLE?> LaunchOnStaAsync(string verb, HWND owner)
    {
        var launched = new TaskCompletionSource<HANDLE?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                launched.SetResult(Launch(verb, owner));
            }
#pragma warning disable CA1031 // Not caught here, it would end the process; the caller logs it and the fix fails.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                launched.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "thermi's UAC prompt",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return launched.Task;
    }

    // sc.exe from Windows' own folder, as Windows reports it, never from a PATH; its process, or null when the prompt was
    // refused.
    private static unsafe HANDLE? Launch(string verb, HWND owner)
    {
        PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
        fixed (char* runas = "runas", file = Path.Combine(Environment.SystemDirectory, "sc.exe"), arguments = $"start {Service} {verb}")
        {
            var info = new SHELLEXECUTEINFOW
            {
                cbSize = (uint)sizeof(SHELLEXECUTEINFOW),
                // The thread ends as soon as the call returns, so none of the shell's work may be left on it.
                fMask = PInvoke.SEE_MASK_NOCLOSEPROCESS | PInvoke.SEE_MASK_NOASYNC,
                hwnd = owner,
                lpVerb = runas,
                lpFile = file,
                lpParameters = arguments,
                nShow = (int)SHOW_WINDOW_CMD.SW_HIDE,
            };
            if (PInvoke.ShellExecuteEx(ref info))
            {
                return info.hProcess;
            }

            var error = Marshal.GetLastPInvokeError();
            return error == Cancelled ? null : throw new Win32Exception(error);
        }
    }

    private static unsafe int ExitCode(HANDLE process)
    {
        uint code;
        return PInvoke.GetExitCodeProcess(process, &code) ? (int)code : StartSensors.Failed;
    }
}

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Thermi.Tests.Rules;

public sealed partial class RepoRulesTests
{
    // The files of the Windows projects that call no Windows-only API, and why each stays there all the same.
    private static readonly Dictionary<string, string> NeedNoWindowsApi = new(StringComparer.Ordinal)
    {
        ["Thermi.Windows/Commands/ThermiCommands.cs"] = "thermi.exe's own command beside every OS's: the mode UAC raises, a Windows program",
        ["Thermi.Windows/Logging/LogEvents.cs"] = "the events of the Windows code's classes, which log nothing else",
        ["Thermi.Windows/Tray/TrayChoices.cs"] = "what a row of the tray's and an overlay's Win32 menus does",
        ["Thermi.Windows/Ui/Views/WindowAgents.cs"] = "the AI agents section's answers from Windows: the machine's and user's PATH, the launcher's folder",
        ["Thermi.Windows/Ui/Web/WindowLinks.cs"] = "opens a file or a link through Windows' Explorer, by its full path",
        ["Thermi.Windows/Updates/WindowReopen.cs"] = "when the window Restart to update closed opens again, from the overlay's thermi.exe or its own",
        ["Thermi.Windows/Updates/ThermiPaths.cs"] = "Windows' install layout: Program Files, the per-user folder, the .exe names",
        ["Thermi.Sensors.Windows/Install/AdoptUndo.cs"] = "what the MSI's rollback puts back: the services' image paths, Installed apps' entry",
        ["Thermi.Sensors.Windows/Install/ISystemSetup.cs"] = "what an install changes in Windows: the services, sc.exe, Installed apps",
        ["Thermi.Sensors.Windows/Children/ChildHost.cs"] = "the sensor host's side of its children: when each starts, is read, replaced or ended",
        ["Thermi.Sensors.Windows/Children/ChildHost.Said.cs"] = "what ChildHost logs of its children's lines, beside it",
        ["Thermi.Sensors.Windows/Children/ChildHost.Coolers.cs"] = "ChildHost's handing of the GPUs' coolers between its children, beside it",
        ["Thermi.Sensors.Windows/Children/ChildHost.Adlx.cs"] = "what ChildHost tells the GPUs' child of the cards AMD's ADLX tunes, beside it",
        ["Thermi.Sensors.Windows/Gpus/IAdlxFans.cs"] = "the cards AMD's ADLX library tunes, as its driver's amdadlx64.dll, on Windows alone, answers",
        ["Thermi.Sensors.Windows/Gpus/AdlxCoolers.cs"] = "the GPUs' child's curves on the cards AMD's ADLX library tunes, on Windows alone",
        ["Thermi.Sensors.Windows/Children/HostedChild.cs"] = "a child ChildHost started: its silence, its first line's wait and what the host said of it",
        ["Thermi.Sensors.Windows/Children/ChildCommand.cs"] = "what ChildHost starts for each child: thermi-sensors.exe beside it, its argument and periods",
        ["Thermi.Sensors.Windows/Service/ProcessText.cs"] = "the command line and environment block CreateProcess takes, as Windows' rules write them",
        ["Thermi.Sensors.Windows/Install/SetupRefusedException.cs"] = "sc.exe's refusal, which ISystemSetup throws",
        ["Thermi.Sensors.Windows/Fans/FanControl.cs"] = "the Windows service's fans, over LibreHardwareMonitor's board group and its bus mutex",
        ["Thermi.Sensors.Windows/Fans/FanControl.Board.cs"] = "FanControl's opening of the board, beside it",
        ["Thermi.Sensors.Windows/Fans/FanControl.Calibrate.cs"] = "FanControl's calibrations, beside it",
        ["Thermi.Sensors.Windows/Fans/FanControl.Crash.cs"] = "FanControl's way back after a crash, beside it",
        ["Thermi.Sensors.Windows/Fans/FanControl.Door.cs"] = "FanControl's answers to the fans' pipe, beside it",
        ["Thermi.Sensors.Windows/Fans/FanControl.Hold.cs"] = "FanControl's holds and give-backs, beside it",
        ["Thermi.Sensors.Windows/Fans/FanControl.Coolers.cs"] = "FanControl's GPU coolers, which the GPUs' child sets, and how it reaches them",
        ["Thermi.Sensors.Windows/Fans/Host/FanHost.cs"] = "the fans in the Windows service: FanControl over the host's library, its threads and its pipe",
        ["Thermi.Sensors.Windows/Fans/FanLog.cs"] = "the events of the Windows service's fans, which log nothing else",
        ["Thermi.Sensors.Windows/Fans/Board/GigabyteSaved.cs"] = "a Gigabyte board's way back, by reflection on the LibreHardwareMonitor the service pins",
        ["Thermi.Sensors.Windows/Fans/Board/IFanBoard.cs"] = "the board's headers as LibreHardwareMonitor's controls, which tests replace",
        ["Thermi.Sensors.Windows/Install/MachineFolders.cs"] = "%ProgramData%'s folders the Windows services log and dump in, checked by AdminFolder",
        ["Thermi.Sensors.Windows/Logging/HostLog.cs"] = "a mode's log of the Windows service: the event log beside its file",
        ["Thermi.Sensors.Windows/Logging/HostLogs.cs"] = "where each mode of the Windows service logs: the event log, %ProgramData% or the user's folder",
        ["Thermi.Sensors.Windows/Reading/DeviceUpdates.cs"] = "LibreHardwareMonitor's devices updated in turn, each within its patience",
        ["Thermi.Sensors.Windows/Reading/ReadPace.cs"] = "LibreHardwareMonitor's update pace and its speeds, for its devices alone",
        ["Thermi.Sensors.Windows/Reading/ReadingRules.cs"] = "what the service mends in what LibreHardwareMonitor reads",
        ["Thermi.Sensors.Windows/Service/SensorCommands.cs"] = "thermi-sensors' command line: the Windows service, its install and fixes",
        ["Thermi.Sensors.Windows/Updates/ManifestClient.cs"] = "the services' update check and downloads, which the Mac's service links in",
        ["Thermi.Sensors.Windows/Updates/ManifestClient.Download.cs"] = "the Windows service's downloads, into its folder that only administrators change",
        ["Thermi.Sensors.Windows/Updates/Unpacker.cs"] = "the Windows updater's unpacking under Program Files, checked against its signed catalog",
        ["Thermi.Sensors.Windows/Updates/UpdateBuild.cs"] = "the Windows updater's build: its Authenticode signers and the MSI it takes",
    };

    // The files of the Linux projects that call no Linux-only API, and why each stays there all the same.
    private static readonly Dictionary<string, string> NeedNoLinuxApi = new(StringComparer.Ordinal)
    {
        ["Thermi.Linux/Agents/FoundSurfaces.cs"] = "the surfaces the overlay found, kept in the session's runtime folder, as Linux's sessions have",
        ["Thermi.Linux/Agents/LinuxAbout.cs"] =
            "the channel as the files of apt's and dnf's repositories name it, and pacman's record of the AUR's package, which only Linux has",
        ["Thermi.Linux/Agents/LinuxReport.cs"] =
            "a report's journal, cores and Wi-Fi networks, from journalctl, coredumpctl, apport's folder, find and nmcli, which only Linux has",
        ["Thermi.Linux/Agents/SystemProgram.cs"] =
            "systemctl, systemd-run, pkexec and a report's journalctl, coredumpctl, nmcli and find, each run by the path Linux's packages give it",
        ["Thermi.Linux/Agents/UserUnit.cs"] = "the start at sign-in as the overlay's systemd user unit, through systemctl, which only Linux has",
        ["Thermi.Linux/Fans/LinuxFans.cs"] = "the Linux service's fans: its socket, as the sensors' is trusted, and its verbs behind polkit's prompt",
        ["Thermi.Linux/Commands/Preview.cs"] = "thermi preview on Linux: the shared preview painted by Linux's Cairo painter, as Windows' paints it with GDI+",
        ["Thermi.Linux/Frames/ToldApps.cs"] = "the windows a Linux desktop tells, as GNOME's extension, KWin's script and Sway's tree tell them",
        ["Thermi.Linux/Gnome/ShellSurfaces.cs"] = "GNOME's surfaces, thermi's Shell extension, spoken to through the link to it on the session's bus",
        ["Thermi.Linux/Gnome/ShellIcons.cs"] = "thermi's icons in GNOME's top bar, which only its Shell extension shows",
        ["Thermi.Linux/Gnome/ShellFace.cs"] = "what thermi's GNOME Shell extension declares on the session's bus, read from its introspection",
        ["Thermi.Linux/Hotkeys/KeyNames.cs"] = "a hotkey by the names GTK, the GlobalShortcuts portal and X11's keysyms give its keys",
        ["Thermi.Linux/Tray/DesktopTray.cs"] = "Core's tray icons on a Linux desktop, through the Shell's extension or StatusNotifierItem",
        ["Thermi.Linux/Tray/TrayClicks.cs"] = "a click or a double-click on a tray icon, as Windows tells them and no Linux tray does",
        ["Thermi.Linux/Tray/ThermiNotices.cs"] = "Core's notices as the desktop's own notifications, by the action ids of their buttons",
        ["Thermi.Linux/Tray/TrayIcons.cs"] = "what a Linux desktop's tray shows of thermi's icons, which each desktop serves its own way",
        ["Thermi.Linux/Logging/LinuxLog.cs"] = "the overlay's log events on Linux, which only its host raises",
        ["Thermi.Linux/Overlay/DragShow.cs"] = "a drag as Linux's surfaces show it, its pill and marks each a picture of its own over the windows",
        ["Thermi.Linux/Overlay/IOverlaySurfaces.cs"] = "where a Linux desktop shows thermi's pictures: GNOME's extension, layer surfaces or X11 windows",
        ["Thermi.Linux/Overlay/OverlayParts.cs"] = "what the overlays on Linux share on the host's GLib main loop, the desktop's surfaces among it",
        ["Thermi.Linux/Overlay/OverlayPointer.cs"] = "the pointer on an overlay as Linux's surfaces tell it, each event by the kind the extension names",
        ["Thermi.Linux/Sensors/DatagramEcho.cs"] = "the ping over the datagram ICMP socket and IP_RECVERR, as only Linux gives them a user",
        ["Thermi.Linux/Updates/SystemUpdates.cs"] =
            "the updates switch as thermi's apt or dnf repository file, changed behind pkexec under polkit's action, which only Linux has",
        ["Thermi.Linux/Window/LinuxFixes.cs"] = "the overlay and the sensor service started through systemd and polkit, which only Linux has",
        ["Thermi.Linux/Window/SignIn.cs"] = "the overlay's start at sign-in where a Linux desktop brings no graphical session for systemd",
        ["Thermi.Linux/Window/WindowPainter.cs"] = "the window's previews painted by Linux's Cairo painter, as Windows' Painter paints them with GDI+",
        ["Thermi.Linux/X11/RootWatch.cs"] = "what an X11 window manager says on the root window, read on thermi's own XCB connection",
        ["Thermi.Sensors.Linux/Reading/ChipKinds.cs"] = "what each of the kernel's hwmon drivers measures, by the name only Linux gives it",
        ["Thermi.Sensors.Linux/Reading/ChipPace.cs"] = "how often a board's hwmon chip is read, by what its Linux driver costs the CPU",
        ["Thermi.Sensors.Linux/Frames/FrameRecording.cs"] = "--frames on Linux, on the frames' abstract socket only Linux has",
        ["Thermi.Sensors.Linux/Frames/LayerFrames.cs"] = "the frames of the Linux service's own socket, named as only Linux's abstract sockets are",
        ["Thermi.Sensors.Linux/Serving/SensorCommands.cs"] = "the Linux service's own command line, whose trees and roots are the kernel's files",
        ["Thermi.Sensors.Linux/Serving/RootFile.cs"] = "a file under /etc the Linux verbs swap in as root through pkexec, with a Unix mode from its creation",
        ["Thermi.Sensors.Linux/Fans/FanControl.Calibrate.cs"] = "FanControl's calibration and its answers to the fans' socket, beside it",
        ["Thermi.Sensors.Linux/Fans/FanControl.Hold.cs"] = "FanControl's holds and give-backs of hwmon's pwm files, beside it",
        ["Thermi.Sensors.Linux/Fans/FanLoop.cs"] = "the Linux service's fans' thread, which tells systemd's watchdog each second",
        ["Thermi.Sensors.Linux/Fans/FanPrograms.cs"] = "the fan programs running as systemd's units, from the invocations systemd keeps under /run",
        ["Thermi.Sensors.Linux/Fans/FanVerbs.cs"] = "fans on, off and calibrate: /etc/thermi/fans and the unit's start at boot, through systemctl",
        ["Thermi.Sensors.Linux/Fans/FansSocket.cs"] = "the fans' Unix socket systemd hands the service, and logind's session of each client",
        ["Thermi.Sensors.Linux/Fans/FansStore.cs"] = "fans.json in the state folder systemd makes the Linux service, with Unix modes only its user reads",
        ["Thermi.Sensors.Linux/Updates/UpdatesVerbs.cs"] = "the updates verbs: apt's or dnf's repository file and unattended-upgrades' drop-in, as root",
    };

    // The libraries a Linux project calls by hand, and why: GirCore generates the rest from GObject's introspection data
    // (docs/adr/0019-linux.md), as CsWin32 does Win32's.
    private static readonly Dictionary<string, string> DeclaredByHand = new(StringComparer.Ordinal)
    {
        ["libnvidia-ml.so.1"] = "NVML, NVIDIA's driver library, has no introspection data, and loads only where the driver is installed",
        ["libgtk4-layer-shell.so.0"] = "gtk4-layer-shell's few calls, which GirCore does not ship",
        ["libc"] = "dlopen, to load gtk4-layer-shell before GTK, which .NET's NativeLibrary cannot load for every library after; "
            + "mallopt, to cap malloc's arenas in an overlay no unit started, as no API of .NET's does; "
            + "and syscall, for pidfd_open and pidfd_send_signal, which end a process checked by its start, as .NET has no pidfd",
        ["libX11.so.6"] = "Xlib's few calls for an overlay's window on X11, which has no introspection data",
        ["libgtk-4.so.1"] = "GDK's X11 calls, gdk_x11_*, which GTK's introspection data leaves out",
        ["libXext.so.6"] = "X11's input shape of an overlay's window, which GDK 4 does not set from its input region",
        ["libxcb.so.1"] = "XCB's few calls to grab hotkeys and watch the root window on X11, on connections of thermi's own; it has no introspection data",
        ["libXrandr.so.2"] = "RandR's EDID of a monitor's output on X11, which GDK does not tell, for its id",
    };

    // The files of the macOS projects that call no macOS-only API, and why each stays there all the same.
    private static readonly Dictionary<string, string> NeedNoMacOSApi = new(StringComparer.Ordinal)
    {
        ["Thermi.MacOS.Cli/Agents/LaunchAgents.cs"] = "the plists of thermi's LaunchAgents, which only a Mac's launchd reads",
        ["Thermi.MacOS.Cli/Agents/MacAgentEnvironment.cs"] = "the Mac's answers to the agents' commands, each through a file of its project that calls macOS",
        ["Thermi.MacOS.Cli/Agents/OpenAtLogin.cs"] = "Open at login, as the overlay's LaunchAgent and the person's launchd keep it",
        ["Thermi.MacOS.Cli/Agents/OverlayState.cs"] = "the monitors the running overlay places its overlays on, which it tells thermi-cli on a Mac",
        ["Thermi.MacOS.Cli/Sensors/MacSocketFeed.cs"] =
            "the service's socket in the person's Library, trusted when the Mac's kernel says the person serves it, or launchd from a file of theirs",
        ["Thermi.MacOS/Agents/Registration.cs"] = "thermi register and unregister, which load the agents into the person's launchd and take them out",
        ["Thermi.MacOS/Desktop/FullScreen.cs"] = "an app full screen on a Mac's monitor, as the window server lists its windows",
        ["Thermi.MacOS/Hotkeys/MacHotkeys.cs"] = "the four hotkeys, which Carbon's hot keys of a file of its folder hold on a Mac",
        ["Thermi.MacOS/Link/LinkConnection.cs"] = "the link's frames, over a Unix socket of a file of its folder that calls macOS to trust its peer",
        ["Thermi.MacOS/Link/OverlayLink.cs"] = "the window's end of its link with the overlay, over the sockets of a file of its folder that calls macOS",
        ["Thermi.MacOS/Link/WindowChannel.cs"] = "the overlay's end of its link with the window, over the sockets of a file of its folder that calls macOS",
        ["Thermi.MacOS/Link/WindowHeld.cs"] = "which of the overlay's connections on a Mac's link is the window's, whose leaving wakes the Carbon hotkeys",
        ["Thermi.MacOS/Logging/MacLog.cs"] = "the events of the overlay on a Mac, as AppKit, Carbon and the window server answer it",
        ["Thermi.MacOS/MenuBar/ThermiBar.cs"] = "the menu bar's items and the hotkeys, each through a file of its project that calls macOS",
        ["Thermi.MacOS/Overlay/OverlayHost.Updates.cs"] = "what holds an update's hand-over back on a Mac, read on AppKit's thread each second",
        ["Thermi.MacOS/Updates/AboutUpdates.cs"] = "About's updates on a Mac, through the app in place and launchd's agent, by files that call macOS",
        ["Thermi.MacOS/Updates/OverlayUpdates.cs"] = "the overlay's hand-over on a Mac, through the app in place and launchd's agent, by files that call macOS",
        ["Thermi.MacOS/Overlay/Pointer/EscapeKey.cs"] = "Esc while a press holds an overlay, which Carbon's hot keys hold on a Mac",
        ["Thermi.MacOS/Overlay/Pointer/SnapMarks.cs"] = "a drag's snap marks, each in a panel of AppKit's",
        ["Thermi.MacOS/Program.cs"] = "thermi's command line on a Mac, each command through a file of its project that calls macOS",
        ["Thermi.MacOS/Window/CliLink.cs"] = "thermi-cli's link onto a Mac's PATH, behind osascript's prompt for an administrator, from an app codesign checks",
        ["Thermi.Sensors.MacOS/Reading/BatteryReader.cs"] = "a MacBook's battery, as only a Mac's registry holds it, in AppleSmartBattery",
        ["Thermi.Sensors.MacOS/Reading/BoardReader.cs"] = "the SMC's fans, power and temperatures and the HID sensors, which only a Mac has",
        ["Thermi.Sensors.MacOS/Reading/Chip.cs"] = "IOReport's energy and performance states and the DVFS tables of pmgr, which only Apple's chips give",
        ["Thermi.Sensors.MacOS/Reading/CpuReader.cs"] = "the CPU of Apple's chips, as the SMC's keys, Mach's ticks and IOReport's states tell it",
        ["Thermi.Sensors.MacOS/Reading/DriveReader.cs"] = "the drives as IOKit's block storage drivers count what they moved",
        ["Thermi.Sensors.MacOS/Reading/GpuReader.cs"] = "the GPU of Apple's chips, as its AGX accelerator and IOReport tell it",
        ["Thermi.Sensors.MacOS/Reading/MacSensors.cs"] = "every sensor a Mac gives, through the source of what IOKit, sysctl and Mach answer",
        ["Thermi.Sensors.MacOS/Reading/MemoryReader.cs"] = "the RAM as Mach's counts of pages and sysctl's sizes tell it",
        ["Thermi.Sensors.MacOS/Reading/NetworkReader.cs"] = "the adapters as sysctl's interface MIB counts them and IOKit's registry tells them apart",
        ["Thermi.Sensors.MacOS/Reading/SmcValues.cs"] = "the SMC's keys of the chip, found once and read once a second",
        ["Thermi.Sensors.MacOS/Serving/SensorCommands.cs"] = "the macOS service's own command line, whose recordings hold what IOKit answered",
        ["Thermi.Sensors.MacOS/Updates/AppSignature.cs"] = "an app's code signature and notarization, as Apple's codesign judges them on a Mac",
        ["Thermi.Sensors.MacOS/Updates/AppSwap.cs"] = "the swap of thermi.app, through the Native folder's renamex_np",
        ["Thermi.Sensors.MacOS/Updates/AppUnpacker.cs"] = "the app's zip as a Mac's ditto packs it, unpacked with the Unix modes it packed",
        ["Thermi.Sensors.MacOS/Updates/MacUpdateBuild.cs"] = "the Mac updater's build: the Developer ID team whose apps it takes",
        ["Thermi.Sensors.MacOS/Updates/MacUpdater.cs"] = "the Mac service's updates of thermi.app, each step through a file of its folder that calls macOS",
        ["Thermi.Sensors.MacOS/Updates/Programs.cs"] = "the programs of a Mac the updater runs: codesign and the new app's own",
        ["Thermi.Sensors.MacOS/Updates/ServiceLog.cs"] = "the Mac service's log, in the person's Logs folder, where Console finds it",
        ["Thermi.Sensors.MacOS/Updates/ServiceProbe.cs"] = "a new app's service, started apart on a socket of its own, as Windows' watchdog waits for one",
        ["Thermi.Sensors.MacOS/Updates/UpdateFolder.cs"] = "the Mac's update folder in the person's Application Support, and the app kept there",
        ["Thermi.Sensors.MacOS/Updates/UpdateStateFile.cs"] = "the Mac's updates' state and its check's lock, shared by its service and its settings window",
        ["Thermi.Sensors.MacOS/Source/IMac.cs"] = "what a Mac's IOKit, sysctl and Mach answer each second, which a recording replays",
        ["Thermi.Sensors.MacOS/Source/LiveMac.cs"] = "the Mac itself, through the calls of the Native folder",
        ["Thermi.Sensors.MacOS/Source/MacJson.cs"] = "how a recording keeps what a Mac's IOKit answered",
        ["Thermi.Sensors.MacOS/Source/RecordedMac.cs"] = "a recording of what a Mac's IOKit answered, replayed in its place",
        ["Thermi.Sensors.MacOS/Source/RecordingMac.cs"] = "what a Mac's IOKit answers, kept as a recording while the readers read it",
    };

    // The libraries a macOS project calls by hand, and why: .NET's macOS bindings call the frameworks (docs/adr/0021-macos.md),
    // and what they leave out, and what a project of plain .NET with no bindings calls, is listed here.
    private static readonly Dictionary<string, string> MacDeclaredByHand = new(StringComparer.Ordinal)
    {
        ["/System/Library/Frameworks/IOKit.framework/IOKit"] =
            "the registry, the SMC's user client and the HID event system's sensors, for the service, which is plain .NET with no bindings",
        ["/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation"] =
            "the strings, numbers and dictionaries IOKit and IOReport answer in, for the service, which is plain .NET with no bindings; "
            + "and in thermi the window server's list of windows and the attributed strings a text is laid out from, read each second, "
            + "which .NET's bindings would wrap anew each time, each wrapper holding a GC handle until a full collection",
        ["/System/Library/Frameworks/CoreText.framework/CoreText"] =
            "a text's line laid out from CoreFoundation's attributed string, which .NET's bindings take only as their own NSAttributedString",
        ["/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics"] =
            "the windows on the screen and each monitor's maker, model and serial numbers, which .NET's bindings leave out, and the window "
            + "server's switch that lets an app never active set the pointer's shape, and whether a session has the window server at all",
        ["/System/Library/Frameworks/Carbon.framework/Carbon"] = "Carbon's hot keys, which reach an app that is never active with no permission asked",
        ["/System/Library/Frameworks/Security.framework/Security"] =
            "SessionGetInfo's session of the caller, which tells thermi-cli, plain .NET with no bindings, a login over SSH",
        ["/usr/lib/libIOReport.dylib"] = "IOReport, the chip's energy and performance states, which macOS ships with no header and nothing binds",
        ["/usr/lib/libSystem.B.dylib"] =
            "Mach's counters, sysctl, launchd's launch_activate_socket, geteuid, lstat's owner of a file, realpath, "
            + "proc_pidpath and proc_pidpath_audittoken's programs of a link's ends, setsid, kill's end of thermi's other processes "
            + "and of a process the person ends, proc_listallpids and proc_pidinfo's processes with mach_timebase_info's unit of their "
            + "CPU time, clock_gettime_nsec_np's clock that counts the time asleep, and for an update renamex_np's swap of two folders and "
            + "access, which .NET does not wrap",
    };

    // CsWin32 generates every Win32 declaration from a NativeMethods.txt, GirCore every GObject library's, and .NET's macOS
    // bindings every framework's; one written by hand is a layout nobody checks. A Linux or macOS project's may call by hand
    // only its OS's libraries listed, by name or by a constant of its file.
    [Fact]
    public void NoWin32CallIsDeclaredByHand()
    {
        var declared = RepoFiles([".cs"]).SelectMany(path =>
        {
            var text = File.ReadAllText(path);
            var file = Relative(path).Replace('\\', '/');
            (Dictionary<string, string>? Listed, string How) rule = LinuxProject().IsMatch(file) ? (DeclaredByHand, "generate it with GirCore")
                : MacOSProject().IsMatch(file) ? (MacDeclaredByHand, "call it through .NET's macOS bindings")
                : (null, "");
            var (listed, how) = rule;
            return File.ReadLines(path)
                .Select((line, index) => (Import: HandImport().Match(line), Number: index + 1))
                .Where(entry => entry.Import.Success && listed?.ContainsKey(Library(entry.Import.Groups["library"].Value, text)) != true)
                .Select(entry => listed is not null
                    ? $"{Relative(path)}:{entry.Number} declares a call by hand: {how}, or list its library here with why"
                    : $"{Relative(path)}:{entry.Number} declares a Win32 call by hand: list it in NativeMethods.txt");
        });

        AssertNone(declared);
    }

    // The library an import names: a string, or a constant its file declares.
    private static string Library(string named, string text)
    {
        var constant = $@"\bconst\s+string\s+{Regex.Escape(named.Split('.')[^1])}\s*=\s*""(?<library>[^""]*)""";
        return named.StartsWith('"') ? named.Trim('"') : Regex.Match(text, constant, RegexOptions.None, TimeSpan.FromSeconds(1)).Groups["library"].Value;
    }

    // The attribute anywhere in a line: qualified, with its Attribute suffix, or after another one in the same brackets.
    [GeneratedRegex(
        @"\b(DllImport|LibraryImport)(Attribute)?\s*\(\s*(?<library>""[^""]*""|[\w.]+)?", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HandImport();

    // A file of a Linux project, or of the Linux tests.
    [GeneratedRegex(@"^(src|tests)/Thermi(\.\w+)*\.Linux(\.Tests)?/", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LinuxProject();

    // A file of a macOS project, one of its parts, as Thermi.MacOS.Cli, or of the macOS tests.
    [GeneratedRegex(@"^(src|tests)/Thermi(\.\w+)*\.MacOS(\.\w+)?/", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MacOSProject();

    // A project that runs on one OS alone, though it targets plain .NET: Linux's, and macOS's and their parts.
    [GeneratedRegex(@"\.(?<os>Linux|MacOS)(\.\w+)?$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OsProjectName();

    // What every OS's host shares runs on any OS (docs/adr/0018-shared-and-windows-projects.md): it targets plain net10.0,
    // and no project it builds on, however far down, targets Windows or macOS alone or is one of Linux's or macOS's, which
    // target plain net10.0 too but run on their OS alone.
    [Fact]
    public void SharedProjectsNeedNoWindows()
    {
        string[] shared = ["Thermi.Core", "Thermi.App", "Thermi.Cli", "Thermi.Client"];

        AssertNone(shared.SelectMany(name => OsOnly(name, Path.Combine(Root, "src", name, $"{name}.csproj"))));
    }

    // The project and every project it references whose target framework is not plain .NET, or that is Linux's or macOS's.
    private static IEnumerable<string> OsOnly(string shared, string project)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>([Path.GetFullPath(project)]);
        while (pending.TryPop(out var next))
        {
            if (!seen.Add(next))
            {
                continue;
            }

            var xml = XDocument.Load(next);
            var target = string.Concat(xml.Descendants()
                .Where(node => node.Name.LocalName is "TargetFramework" or "TargetFrameworks").Select(node => node.Value));
            if (target.Length == 0 || target.Contains("-windows", StringComparison.OrdinalIgnoreCase)
                || target.Contains("-macos", StringComparison.OrdinalIgnoreCase))
            {
                yield return $"{shared} builds on {Relative(next)}, which targets {(target.Length == 0 ? "no framework of its own" : target)}";
            }

            if (OsProjectName().Match(Path.GetFileNameWithoutExtension(next)) is { Success: true } os)
            {
                yield return $"{shared} builds on {Relative(next)}, which runs on {os.Groups["os"].Value} alone";
            }

            foreach (var reference in xml.Descendants().Where(node => node.Name.LocalName == "ProjectReference"))
            {
                var path = reference.Attribute("Include")!.Value.Replace('\\', Path.DirectorySeparatorChar);
                pending.Push(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(next)!, path)));
            }
        }
    }

    // The Windows projects hold what only Windows runs (docs/adr/0018-shared-and-windows-projects.md): each file uses a
    // Windows-only API, or declares a type that derives from or implements a type of its project that does, or is listed
    // above with why it stays. Naming such a type is not enough: logic any OS shares goes to Core, Thermi.App or Thermi.Cli.
    [Fact]
    public void WindowsProjectsHoldOnlyWhatNeedsWindows() =>
        AssertNone(OsProjectFindings("Windows", (_, code) => WindowsApi().IsMatch(code), NeedNoWindowsApi));

    // The Linux projects, likewise, hold what only Linux runs (docs/adr/0019-linux.md): GirCore's GTK, WebKit, Cairo, Pango
    // and D-Bus, the kernel's files, the socket and its peer's credentials, systemd, NVML and gtk4-layer-shell. And none
    // subscribes to a GirCore event, whose handler nothing disconnects: GLib aborts thermi where GirCore's finalizer
    // invalidates the closure as its object dies on the main loop.
    [Fact]
    public void LinuxProjectsHoldOnlyWhatNeedsLinux()
    {
        Assert.NotEmpty(Directory.EnumerateDirectories(Path.Combine(Root, "src"), "*.Linux"));
        AssertNone(OsProjectFindings("Linux", (_, code) => LinuxApi().IsMatch(code), NeedNoLinuxApi).Concat(GirCoreEvents()));
    }

    // The macOS projects, likewise, hold what only macOS runs (docs/adr/0021-macos.md): .NET's bindings of AppKit, WebKit and
    // the other frameworks, by their namespaces, and in thermi itself by their types, which .NET for macOS's implicit usings
    // name alone; the calls declared by hand of the libraries listed above, IOKit's, IOReport's and libSystem's; and
    // launchd's command. A name of IOKit's in a string, as an SMC key's, is a name any OS can hold, and ties nothing.
    [Fact]
    public void MacOSProjectsHoldOnlyWhatNeedsMacOS()
    {
        Assert.NotEmpty(Directory.EnumerateDirectories(Path.Combine(Root, "src"), "*.MacOS"));
        AssertNone(OsProjectFindings("MacOS", UsesMacOS, NeedNoMacOSApi));
    }

    private static bool UsesMacOS(string file, string code) =>
        MacOSApi().IsMatch(code)
        || (file.StartsWith("Thermi.MacOS/", StringComparison.Ordinal) && MacOSBindingType().IsMatch(code))
        || HandImport().Matches(code).Any(import => MacDeclaredByHand.ContainsKey(Library(import.Groups["library"].Value, code)));

    // Each file of the projects named for the OS that uses no API of its own, nor declares a type that derives from or
    // implements a type of its project that does, and is not listed with why; and each listed one that is gone or uses one.
    private static IEnumerable<string> OsProjectFindings(string os, Func<string, string, bool> uses, Dictionary<string, string> listed)
    {
        // A project of the OS's own, or one of its parts, as Thermi.MacOS.Cli.
        var files = Directory.EnumerateDirectories(Path.Combine(Root, "src"), $"*.{os}")
            .Concat(Directory.EnumerateDirectories(Path.Combine(Root, "src"), $"*.{os}.*"))
            .SelectMany(project => FilesUnder(project).Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .Select(path => (Name: Path.GetRelativePath(Path.Combine(Root, "src"), path).Replace('\\', '/'),
                    Project: Path.GetFileName(project), Code: CodeComment().Replace(File.ReadAllText(path), ""))))
            .ToList();
        var tied = files.Where(file => uses(file.Name, file.Code)).Select(file => file.Name).ToHashSet(StringComparer.Ordinal);
        for (var grew = true; grew;)
        {
            var types = files.Where(file => tied.Contains(file.Name))
                .SelectMany(file => DeclaredType().Matches(file.Code).Select(match => (file.Project, Type: match.Groups["type"].Value)))
                .ToHashSet();
            var more = files.Where(file => !tied.Contains(file.Name) && BaseList().Matches(file.Code).Any(declared => types.Any(type =>
                    type.Project == file.Project
                    && Regex.IsMatch(declared.Groups["bases"].Value, $@"\b{type.Type}\b", RegexOptions.None, TimeSpan.FromSeconds(1)))))
                .Select(file => file.Name).ToList();
            tied.UnionWith(more);
            grew = more.Count > 0;
        }

        var names = files.Select(file => file.Name).ToHashSet(StringComparer.Ordinal);
        return names.Where(name => !tied.Contains(name) && !listed.ContainsKey(name))
            .Select(name => $"src/{name} uses no {os}-only API: move it to a shared project, or list it here with why it stays")
            .Concat(listed.Keys.Where(name => !names.Contains(name) || tied.Contains(name))
                .Select(name => $"src/{name} is listed as needing no {os}-only API, but it is gone or uses one: drop it from the list"));
    }

    [GeneratedRegex(
        @"\bWindows\.Win32\b|\bPInvoke\.|\bMicrosoft\.Win32\b|\bMicrosoft\.Web\.WebView2\b|\bSystem\.Drawing\b|\bSystem\.ServiceProcess\b"
            + @"|\bSystem\.Security\.(AccessControl|Principal)\b|\bEventLog\w*|\bLibreHardwareMonitor\b|\bThermi\.Trust\b|""runas"""
            + @"|\bSupportedOSPlatform\(""windows",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex WindowsApi();

    // GirCore's namespaces, the kernel's files, a Unix socket and its peer's credentials, the platform's attribute, systemd's
    // command and the variables it hands a service, the libraries that only Linux has, and glibc's malloc options.
    [GeneratedRegex(
        @"\b(Gtk|Gdk|Gio|GLib|Cairo|Pango|PangoCairo|WebKit)(\.|\s*;)|""/(sys|proc)/|\bUnixDomainSocketEndPoint\b|\bSO_PEERCRED\b"
            + @"|\bSupportedOSPlatform\(""linux""|""(systemctl|LISTEN_FDS|LISTEN_PID|NOTIFY_SOCKET)"""
            + @"|\b(?i:nvml)\w*|\blibnvidia-ml\b|\bgtk4-layer-shell\b|\bgtk_layer_\w+|""mallopt""",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex LinuxApi();

    // .NET's bindings of the Mac's frameworks by their namespaces, thermi's own CoreFoundation calls among them, the
    // platform's attribute, and launchd's command.
    [GeneratedRegex(@"\b(AppKit|Foundation|CoreFoundation|WebKit|CoreGraphics|CoreText|UserNotifications|ObjCRuntime)(\.|\s*;)"
            + @"|\bSupportedOSPlatform\(""macos""|""(/bin/)?launchctl""",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex MacOSApi();

    // A type of .NET's bindings by its framework's prefix, as AppKit's NSApplication, which .NET for macOS's implicit usings
    // let go without its namespace in thermi's own project.
    [GeneratedRegex(@"\b(NS|CG|CT|WK|UN)[A-Z][a-z]\w*", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MacOSBindingType();

    [GeneratedRegex(@"\b(class|record|struct|interface|enum)\s+(?<type>\w+)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DeclaredType();

    // A type's declaration up to its body: what follows the colon after its name, type parameters and primary constructor.
    [GeneratedRegex(
        @"\b(class|record|struct|interface)\s+\w+\s*(<[^>]*>)?\s*(\((?>[^()]+|\((?<open>)|\)(?<-open>))*\))?\s*:(?<bases>[^{;]+)",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex BaseList();

    [GeneratedRegex(@"//.*$", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeComment();
}

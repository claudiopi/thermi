using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors.Gpus;
using Thermi.Sensors.Windows.Install;
using Thermi.Sensors.Windows.Service;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.JobObjects;
using Windows.Win32.System.Threading;

namespace Thermi.Sensors.Windows.Gpus;

internal interface IGpuChild : IDisposable
{
    int Id { get; }

    int? Exit { get; }

    /// <summary>Closes the host's end of its pipe, which it exits on at its next line.</summary>
    void Close();

    void Kill();
}

/// <summary>Starts a GPUs' process, which hands each line it writes to <paramref name="line"/>, on a thread of its own.</summary>
internal delegate IGpuChild GpuStart(Action<IGpuChild, GpuLine> line);

/// <summary>
/// A GPUs' process, started as docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md says: in a job that ends it
/// when the host ends, however the host ends; at the host's priority class; with the service's young generation
/// (docs/adr/0011-sensor-service-memory-budget.md) in its environment, whatever the host's own; and inheriting the write end
/// of its pipe, as its standard output, and no other handle of the host's. Lines longer than <see cref="GpuLines.MaxLength"/>,
/// or that are no line, are dropped as if never written.
/// </summary>
internal sealed class GpuProcess : IGpuChild
{
    // A job that could not be made is tried again for the next child, as a child that could not start is.
    private static readonly Lazy<SafeFileHandle> Job = new(MakeJob, LazyThreadSafetyMode.PublicationOnly);

    // Not inheritable until the child's start, so only a process another thread of the host starts in that same instant,
    // as an update's watchdog, could take its end too; its read would then end when that one does.
    private readonly AnonymousPipeServerStream _pipe = new(PipeDirection.In, HandleInheritability.None);
    private readonly SafeFileHandle _process;

    private GpuProcess(string exe, IReadOnlyList<string> args, Action<IGpuChild, GpuLine> line)
    {
        try
        {
            (_process, Id) = Create(exe, ProcessText.CommandLine(exe, args), _pipe.ClientSafePipeHandle);
        }
        catch (Exception)
        {
            // Once handed out, the child's end is closed only this way, not with the pipe.
            _pipe.DisposeLocalCopyOfClientHandle();
            _pipe.Dispose();
            throw;
        }

        _pipe.DisposeLocalCopyOfClientHandle();

        new Thread(() => Read(line)) { IsBackground = true, Name = "thermi GPUs' lines" }.Start();
    }

    public int Id { get; }

    public int? Exit =>
        SensorPInvoke.WaitForSingleObject(_process, 0) == WAIT_EVENT.WAIT_OBJECT_0 && SensorPInvoke.GetExitCodeProcess(_process, out var code)
            ? unchecked((int)code)
            : null;

    /// <summary>What starts <paramref name="exe"/> with <paramref name="args"/> as a GPUs' process.</summary>
    public static GpuStart Starter(string exe, IReadOnlyList<string> args) => line => new GpuProcess(exe, args, line);

    // The handle closes once a read under way returns, as the child's next line comes, which then finds the pipe broken.
    public void Close() => _pipe.Dispose();

    public void Kill() => SensorPInvoke.TerminateProcess(_process, 1);

    public void Dispose()
    {
        _pipe.Dispose();
        _process.Dispose();
    }

    // The job is the host's for its whole life: when the host ends, Windows closes it and ends every child in it.
    private static unsafe SafeFileHandle MakeJob()
    {
        var job = SensorPInvoke.CreateJobObject(null, null);
        var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        var bytes = new ReadOnlySpan<byte>(&limits, sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
        if (job.IsInvalid || !SensorPInvoke.SetInformationJobObject(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, bytes))
        {
            var failed = new Win32Exception();
            job.Dispose();
            throw failed;
        }

        return job;
    }

    private static unsafe (SafeFileHandle Process, int Id) Create(string exe, string commandLine, SafePipeHandle output)
    {
        var job = Job.Value;
        nuint size = 0;
        _ = SensorPInvoke.InitializeProcThreadAttributeList(default, 2, 0, &size);
        var list = (LPPROC_THREAD_ATTRIBUTE_LIST)(void*)Marshal.AllocHGlobal((nint)size);
#pragma warning disable S3869 // The attribute list and STARTUPINFOEXW take raw handles; the pipe and the job hold theirs past the process's start.
        var handles = stackalloc HANDLE[] { (HANDLE)output.DangerousGetHandle() };
        var jobs = stackalloc HANDLE[] { (HANDLE)job.DangerousGetHandle() };
#pragma warning restore S3869
        try
        {
            if (!SensorPInvoke.InitializeProcThreadAttributeList(list, 2, 0, &size))
            {
                throw new Win32Exception();
            }

            try
            {
                Set(list, SensorPInvoke.PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles);
                Set(list, SensorPInvoke.PROC_THREAD_ATTRIBUTE_JOB_LIST, jobs);
                return Start(exe, commandLine, list, handles[0]);
            }
            finally
            {
                SensorPInvoke.DeleteProcThreadAttributeList(list);
            }
        }
        finally
        {
            Marshal.FreeHGlobal((nint)list.Value);
        }
    }

    private static unsafe void Set(LPPROC_THREAD_ATTRIBUTE_LIST list, uint attribute, HANDLE* handle)
    {
        if (!SensorPInvoke.UpdateProcThreadAttribute(list, 0, attribute, handle, (nuint)sizeof(HANDLE), null, (nuint*)null))
        {
            throw new Win32Exception();
        }
    }

    private static unsafe (SafeFileHandle Process, int Id) Start(string exe, string commandLine, LPPROC_THREAD_ATTRIBUTE_LIST list, HANDLE output)
    {
        var startup = new STARTUPINFOEXW { lpAttributeList = list };
        startup.StartupInfo.cb = (uint)sizeof(STARTUPINFOEXW);
        startup.StartupInfo.dwFlags = STARTUPINFOW_FLAGS.STARTF_USESTDHANDLES;
        startup.StartupInfo.hStdOutput = output;
        var priority = (PROCESS_CREATION_FLAGS)SensorPInvoke.GetPriorityClass(SensorPInvoke.GetCurrentProcess());
        var flags = PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT
            | PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW | priority;
        var line = (commandLine + "\0").ToCharArray();
        var young = Installation.YoungGeneration.Split('=');
        var environment = ProcessText.EnvironmentBlock(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [young[0]] = young[1] });
        if (!SensorPInvoke.SetHandleInformation(output, (uint)HANDLE_FLAGS.HANDLE_FLAG_INHERIT, HANDLE_FLAGS.HANDLE_FLAG_INHERIT))
        {
            throw new Win32Exception();
        }

        // The executable named, so no path of the command line is searched, as an unquoted one with a space would be.
        fixed (char* application = exe)
        fixed (char* command = line)
        fixed (char* variables = environment)
        {
            PROCESS_INFORMATION process;
            if (!SensorPInvoke.CreateProcess(application, command, null, null, true, flags, variables, null, (STARTUPINFOW*)&startup, &process))
            {
                throw new Win32Exception();
            }

            SensorPInvoke.CloseHandle(process.hThread);
            return (new SafeFileHandle(process.hProcess, ownsHandle: true), (int)process.dwProcessId);
        }
    }

    // The reads end when the pipe breaks, as the child ended.
    private void Read(Action<IGpuChild, GpuLine> line)
    {
        var chunk = new byte[16 * 1024];
        var lines = new LineBuffer(GpuLines.MaxLength, dropLong: true);
        try
        {
            int count;
            while ((count = _pipe.Read(chunk)) > 0)
            {
                lines.Add(chunk.AsSpan(0, count), each =>
                {
                    if (GpuLines.Read(each) is { } read)
                    {
                        line(this, read);
                    }
                });
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Closed by the host, or by the child's end.
        }
    }
}

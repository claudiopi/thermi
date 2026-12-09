using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Security;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Pipes;

namespace Thermi.Sensors.Windows.Pipe;

/// <summary>
/// A pipe instance of the service's, as <c>NamedPipeServerStreamAcl.Create</c> makes one, with PIPE_REJECT_REMOTE_CLIENTS,
/// which .NET never sets: a client from another PC over SMB holds a network logon too, as SSH's does, which an access list
/// lets in (docs/adr/0024-network-logons-read-the-sensors.md).
/// </summary>
internal static class PipeMaker
{
    /// <summary>
    /// An instance of <paramref name="name"/>, the first one new, so a pipe someone else created is never joined; it sends
    /// alone, or reads too where <paramref name="direction"/> says so.
    /// </summary>
    public static unsafe NamedPipeServerStream Create(string name, PipeSecurity security, bool first, PipeDirection direction, int instances)
    {
        var access = direction == PipeDirection.InOut ? FILE_FLAGS_AND_ATTRIBUTES.PIPE_ACCESS_DUPLEX : FILE_FLAGS_AND_ATTRIBUTES.PIPE_ACCESS_OUTBOUND;
        var open = access | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED | (first ? FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_FIRST_PIPE_INSTANCE : default);
        var mode = NAMED_PIPE_MODE.PIPE_TYPE_BYTE | NAMED_PIPE_MODE.PIPE_READMODE_BYTE | NAMED_PIPE_MODE.PIPE_WAIT | NAMED_PIPE_MODE.PIPE_REJECT_REMOTE_CLIENTS;
        byte[] descriptor;
        // A security object is not safe to read from two threads at once, as two servers in one process do in tests.
        lock (security)
        {
            descriptor = security.GetSecurityDescriptorBinaryForm();
        }

        fixed (char* path = @"\\.\pipe\" + name)
        fixed (byte* bytes = descriptor)
        {
            var attributes = new SECURITY_ATTRIBUTES { nLength = (uint)sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = bytes };
            var read = direction == PipeDirection.InOut ? 64 * 1024u : 0;
            var made = SensorPInvoke.CreateNamedPipe(path, open, mode, (uint)instances, 64 * 1024, read, 0, &attributes);
            if ((nint)made.Value == -1)
            {
                // CsWin32 declares CreateNamedPipeW without SetLastError, so the error is the system's own, read at once.
                var error = Marshal.GetLastSystemError();
                throw Marshal.GetExceptionForHR(unchecked((int)0x80070000) | (error & 0xFFFF)) ?? new Win32Exception(error);
            }

#pragma warning disable CA2000 // The stream it answers owns it, and a stream that cannot be made disposes it below.
            var pipe = new SafePipeHandle((nint)made.Value, ownsHandle: true);
#pragma warning restore CA2000
            try
            {
                return new NamedPipeServerStream(direction, isAsync: true, isConnected: false, pipe);
            }
            catch
            {
                pipe.Dispose();
                throw;
            }
        }
    }
}

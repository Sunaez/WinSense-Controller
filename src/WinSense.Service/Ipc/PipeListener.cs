using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WinSense.Service.Ipc;

/// <summary>Creates the pipe so that only people signed in on this PC can use it.</summary>
static unsafe partial class PipeListener
{
    public const int MaxConnections = 16;
    const uint Duplex = 3, Overlapped = 0x40000000, FirstInstance = 0x80000, RejectRemote = 8;
    const int BufferSize = 4096;

    /// <param name="first">Fail if any program already has a pipe with this name, so nobody can pretend to be the service.</param>
    public static NamedPipeServerStream Create(string name, bool first)
    {
        byte[] descriptor = Permissions().GetSecurityDescriptorBinaryForm();
        fixed (byte* d = descriptor)
        {
            var attributes = new SecurityAttributes { Length = sizeof(SecurityAttributes), Descriptor = d };
            SafePipeHandle handle = CreateNamedPipe(@"\\.\pipe\" + name, Duplex | Overlapped | (first ? FirstInstance : 0), RejectRemote,
                MaxConnections, BufferSize, BufferSize, 0, &attributes);
            int error = Marshal.GetLastPInvokeError();
            if (handle.IsInvalid)
            {
                handle.Dispose();
                throw new Win32Exception(error);
            }
            return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
    }

    internal static PipeSecurity Permissions()
    {
        var security = new PipeSecurity();
        void Rule(WellKnownSidType who, PipeAccessRights rights, AccessControlType type) =>
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(who, null), rights, type));
        Rule(WellKnownSidType.NetworkSid, PipeAccessRights.FullControl, AccessControlType.Deny);
        Rule(WellKnownSidType.LocalSystemSid, PipeAccessRights.FullControl, AccessControlType.Allow);
        Rule(WellKnownSidType.BuiltinAdministratorsSid, PipeAccessRights.FullControl, AccessControlType.Allow);
        // Reading and writing messages, but not adding another server to the same pipe.
        Rule(WellKnownSidType.InteractiveSid, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow);
        return security;
    }

    /// <summary>The Windows session the client belongs to, or null if Windows won't say.</summary>
    public static uint? ClientSession(NamedPipeServerStream pipe) =>
        GetNamedPipeClientSessionId(pipe.SafePipeHandle, out uint session) ? session : null;

    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes
    {
        public int Length;
        public byte* Descriptor;
        public int InheritHandle;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, int maxInstances, int outSize, int inSize, int timeout, SecurityAttributes* attributes);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint session);
}

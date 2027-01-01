using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace COMrade.Core.Instance;

/// <summary>The named pipes COMrade listens on: one only the current user can open, and only from this machine.</summary>
[SupportedOSPlatform("windows")]
internal static class UserPipe
{
    /// <summary>
    /// A pipe instance only the current user can open, and only from this machine: .NET's own
    /// CurrentUserOnly would let the same user in over the network (SMB), so the pipe is created
    /// here with PIPE_REJECT_REMOTE_CLIENTS. The owner is the user, also when elevated, as
    /// <see cref="Mcp.McpPipe.ConnectAsync"/> checks. The first instance must create the pipe: if it
    /// exists, another COMrade of this user serves it, and joining its pipe would split its clients.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The first instance was asked for and the pipe exists.</exception>
    /// <exception cref="IOException">The pipe could not be created.</exception>
    public static NamedPipeServerStream Create(string name, bool first)
    {
        var user = WindowsIdentity.GetCurrent().User!;
        var security = new PipeSecurity();
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        var descriptor = security.GetSecurityDescriptorBinaryForm();

        var pinned = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = pinned.AddrOfPinnedObject(),
            };
            var openMode = PipeAccessDuplex | FileFlagOverlapped | (first ? FileFlagFirstPipeInstance : 0);
            var handle = CreateNamedPipe($@"\\.\pipe\{name}", openMode, PipeRejectRemoteClients, PipeUnlimitedInstances, 0, 0, 0, ref attributes);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw error == ErrorAccessDenied
                    ? new UnauthorizedAccessException($"The pipe {name} already exists.")
                    : new IOException($"The pipe {name} could not be created.", new Win32Exception(error));
            }

            return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
        finally
        {
            pinned.Free();
        }
    }

    private const uint PipeAccessDuplex = 0x00000003;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint FileFlagFirstPipeInstance = 0x00080000;
    private const uint PipeRejectRemoteClients = 0x00000008;
    private const uint PipeUnlimitedInstances = 255;
    private const int ErrorAccessDenied = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public int InheritHandle;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(
        string name,
        uint openMode,
        uint pipeMode,
        uint maxInstances,
        uint outBufferSize,
        uint inBufferSize,
        uint defaultTimeout,
        ref SecurityAttributes securityAttributes);
}

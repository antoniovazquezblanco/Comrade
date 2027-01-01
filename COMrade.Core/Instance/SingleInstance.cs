using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using COMrade.Core.Mcp;

namespace COMrade.Core.Instance;

/// <summary>
/// One COMrade per user session, so that every window is in one process and one MCP server serves
/// them all (a serial port can only be open in one process anyway). The COMrade that starts first
/// holds the place, a named mutex, and listens on a pipe; one that starts later asks it for a window
/// there and ends. Whatever goes wrong while asking, the later one runs on its own, as COMrade did
/// before it held places.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SingleInstance : IDisposable
{
    /// <summary>The mutex's name, which belongs to the user's session; the pipe's name adds the user and the session.</summary>
    public const string DefaultName = "COMrade.Instance";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);
    private const int Attempts = 3;

    private readonly Mutex? _place;
    private readonly CancellationTokenSource _stop = new();

    // A COMrade that holds no place, because it could not tell who does, listens to nobody.
    private SingleInstance(Mutex? place, string? pipeName, Func<Task<bool>>? windowRequested)
    {
        _place = place;
        if (place is not null)
            _ = Task.Run(() => ListenAsync(pipeName!, windowRequested!, _stop.Token));
    }

    /// <summary>
    /// Takes the place of the only COMrade, or asks the COMrade that has it for a window and gives
    /// up: null then, and the caller ends. A COMrade that an assistant started (<paramref name="wantsWindow"/>
    /// false) gives up without asking: nobody is waiting for it.
    /// </summary>
    /// <param name="windowRequested">
    /// Called, on any thread, when another COMrade asks this one for a window; true when it opened
    /// one. The other one runs on its own when it is false, as when this COMrade is quitting.
    /// </param>
    public static SingleInstance? Start(bool wantsWindow, Func<Task<bool>> windowRequested, string name = DefaultName) =>
        Start(wantsWindow, windowRequested, name, Attempts, RetryDelay);

    internal static SingleInstance? Start(bool wantsWindow, Func<Task<bool>> windowRequested, string name, int attempts, TimeSpan retryDelay)
    {
        var pipeName = PipeName(name);
        for (var attempt = 1; ; attempt++)
        {
            Mutex place;
            bool mine;
            try
            {
                place = new Mutex(initiallyOwned: false, name, out mine);
            }
            catch (UnauthorizedAccessException)
            {
                // Held by a COMrade this one may not even open, such as an elevated one.
                return new SingleInstance(null, null, null);
            }

            if (mine)
                return new SingleInstance(place, pipeName, windowRequested);

            place.Dispose();
            if (!wantsWindow)
                return null;

            // Off the caller's thread, whose synchronization context (WinUI's) would deadlock with the wait.
            if (Task.Run(() => RequestWindowAsync(pipeName)).GetAwaiter().GetResult())
                return null;

            // It may be quitting: the place may be free soon.
            if (attempt >= attempts)
                return new SingleInstance(null, null, null);
            Thread.Sleep(retryDelay);
        }
    }

    /// <summary>Gives the place up, so that the next COMrade to start takes it.</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _place?.Dispose();
    }

    private static string PipeName(string name) =>
        $"{name}.{WindowsIdentity.GetCurrent().User?.Value}.{Process.GetCurrentProcess().SessionId}";

    // What the other COMrade does: connect, learn the process that may come to the front, say go and
    // wait for the answer.
    private static async Task<bool> RequestWindowAsync(string pipeName)
    {
        try
        {
            await using var pipe = await McpPipe.ConnectAsync(pipeName, ConnectTimeout, CancellationToken.None);
            using var timeout = new CancellationTokenSource(HandshakeTimeout);

            var process = new byte[sizeof(int)];
            await pipe.ReadExactlyAsync(process, timeout.Token);
            // This COMrade was started by the user just now, and may pass on the right to come to the front.
            AllowSetForegroundWindow(BitConverter.ToInt32(process));

            await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
            var answer = new byte[1];
            return await pipe.ReadAsync(answer, timeout.Token) == 1 && answer[0] == 1;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException or EndOfStreamException)
        {
            return false;
        }
    }

    private static async Task ListenAsync(string pipeName, Func<Task<bool>> windowRequested, CancellationToken stop)
    {
        var first = true;
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = await CreatePipeAsync(pipeName, first, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Somebody else has the pipe: nobody can ask this COMrade for windows.
                return;
            }

            first = false;
            try
            {
                await pipe.WaitForConnectionAsync(stop);
                await ServeAsync(pipe, windowRequested, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // The other COMrade went away, or the window could not open: it runs on its own.
            }
            finally
            {
                await pipe.DisposeAsync();
            }
        }
    }

    // The first instance of the pipe may have to wait: the COMrade that gave the place up may still
    // be closing its own.
    private static async Task<NamedPipeServerStream> CreatePipeAsync(string pipeName, bool first, CancellationToken stop)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return UserPipe.Create(pipeName, first);
            }
            catch (UnauthorizedAccessException) when (first && attempt < 20)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), stop);
            }
        }
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe, Func<Task<bool>> windowRequested, CancellationToken stop)
    {
        var go = new byte[1];
        using (var greeting = WithTimeout(stop))
        {
            await pipe.WriteAsync(BitConverter.GetBytes(Environment.ProcessId), greeting.Token);
            if (await pipe.ReadAsync(go, greeting.Token) != 1)
                return;
        }

        if (!await windowRequested())
            return;

        // The answer stays unread until the other COMrade takes it: wait for it to hang up.
        using var answer = WithTimeout(stop);
        await pipe.WriteAsync(new byte[] { 1 }, answer.Token);
        _ = await pipe.ReadAsync(go, answer.Token);
    }

    private static CancellationTokenSource WithTimeout(CancellationToken stop)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(HandshakeTimeout);
        return timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}

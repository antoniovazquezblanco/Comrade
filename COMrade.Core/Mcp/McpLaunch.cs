using System.Runtime.Versioning;

namespace COMrade.Core.Mcp;

/// <summary>
/// How a COMrade learns that an AI assistant's relay (COMrade.Mcp.exe) started it, to show no window
/// until an assistant needs one. The relay starts COMrade through Explorer, which passes no
/// arguments, so it holds a named event for as long as it waits for the COMrade it started.
/// Also compiled into the relay, which does not reference COMrade.Core, so this file uses nothing
/// else from it.
/// </summary>
[SupportedOSPlatform("windows")]
public static class McpLaunch
{
    /// <summary>
    /// The event's name. Without a prefix it belongs to the user's session, as COMrade does: each
    /// user of the machine has their own.
    /// </summary>
    public const string EventName = "COMrade.Mcp.Launching";

    /// <summary>
    /// For the relay: says that it is starting COMrade, until the result is disposed. Every COMrade
    /// started meanwhile counts as started by an assistant, also when two relays start at once.
    /// </summary>
    public static IDisposable Announce(string name = EventName) =>
        new EventWaitHandle(initialState: true, EventResetMode.ManualReset, name);

    /// <summary>For COMrade: whether a relay is starting COMrade now, so that this one was started by an assistant.</summary>
    public static bool IsAnnounced(string name = EventName)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var announcement))
                return false;

            using (announcement)
                return announcement.WaitOne(0);
        }
        catch (UnauthorizedAccessException)
        {
            // Made by an elevated relay, whose event COMrade, started without elevation through
            // Explorer, is not allowed to open: it exists, so a relay is waiting.
            return true;
        }
    }
}

using COMrade.Core.Ports;
using COMrade.Core.Serial;
using COMrade.Core.Sessions;
using COMrade.Core.Settings;

namespace COMrade.Core.Mcp;

/// <summary>COMrade's windows as AI assistants use them: the device tabs, and opening new ones.</summary>
/// <remarks>Implemented by the app. Called from any thread.</remarks>
public interface IAssistantHost
{
    /// <summary>The device tabs of every window.</summary>
    Task<IReadOnlyList<IAssistantTab>> GetTabsAsync();

    /// <summary>The windows, in the order they opened, each with its device tabs.</summary>
    Task<IReadOnlyList<AssistantWindow>> GetWindowsAsync();

    /// <summary>
    /// The device's tab; a device without one gets a new tab, selected, in the window
    /// <paramref name="window"/> (see <see cref="AssistantWindow.Id"/>), or in the window used last
    /// when it is null. No window is brought to the front.
    /// </summary>
    Task<IAssistantTab> OpenTabAsync(SerialPortInfo port, int? window);

    /// <summary>Opens an empty window. It is not brought to the front.</summary>
    Task<AssistantWindow> OpenWindowAsync();

    /// <summary>Closes the window, and the ports of its tabs.</summary>
    Task<WindowClosing> CloseWindowAsync(int window);

    /// <summary>Selects the tab and brings its window to the front.</summary>
    Task ShowTabAsync(IAssistantTab tab);
}

/// <summary>A COMrade window as AI assistants see it, at the time it was asked for.</summary>
/// <param name="Id">Tells the window from the others for as long as COMrade runs; never used again.</param>
/// <param name="Title">What the window's title bar says.</param>
/// <param name="Active">New tabs open here unless an assistant says otherwise: the window used last.</param>
/// <param name="Tabs">The device tabs of the window; it may have others, such as the settings.</param>
public sealed record AssistantWindow(int Id, string Title, bool Active, IReadOnlyList<IAssistantTab> Tabs);

/// <summary>What closing a window came to.</summary>
public enum WindowClosing
{
    Closed,

    /// <summary>There is no such window, or it closed meanwhile.</summary>
    NotFound,

    /// <summary>
    /// The window is the only one of a COMrade that the user started: it quits with its last window,
    /// and takes the assistants' connection with it.
    /// </summary>
    OnlyWindow,
}

/// <summary>A device tab as AI assistants use it: what they do shows in the tab, as if typed.</summary>
/// <remarks>Implemented by the app. Called from any thread.</remarks>
public interface IAssistantTab
{
    PortSession Session { get; }

    /// <summary>The tab's settings, saved for the device as they change.</summary>
    DeviceSettings Settings { get; }

    /// <summary>The file the tab is logging to, or null.</summary>
    string? LogPath { get; }

    /// <summary>Opens the port, as the tab's Open port button does.</summary>
    Task OpenAsync();

    /// <summary>
    /// Sends bytes as typing does, kept in the traffic as an assistant's; false when the port is not open or failed. Like typing, it
    /// brings the terminal to the newest output. With local echo on, the terminal shows <paramref name="typed"/>: the text as typed,
    /// Enter as CR (none for raw bytes).
    /// </summary>
    Task<bool> SendAsync(byte[] data, string? typed);

    /// <summary>Applies and saves settings, as the port settings do; false when the driver rejects them.</summary>
    Task<bool> ChangeSettingsAsync(DeviceSettings settings);

    /// <summary>Sets DTR and RTS, as the toolbar's toggles do; false when the open port failed to.</summary>
    Task<bool> SetControlLinesAsync(ControlLines lines);

    /// <summary>Clears the terminal, as the toolbar's Clear does.</summary>
    Task ClearAsync();

    /// <summary>Starts logging into the log folder and returns the file; throws <see cref="IOException"/> when it cannot.</summary>
    Task<string> StartLogAsync();

    Task StopLogAsync();

    /// <summary>Shows which assistants use the tab and what they did last. Must return at once.</summary>
    void ShowAssistantStatus(AssistantStatus status);
}

/// <summary>AI assistants using a tab.</summary>
/// <param name="Clients">Assistants connected that have used the tab.</param>
/// <param name="LastAction">What one of them did last, e.g. "Sent \"printenv\"".</param>
/// <param name="LastActionAt">When.</param>
public sealed record AssistantStatus(int Clients, string? LastAction, DateTimeOffset? LastActionAt)
{
    public static AssistantStatus None { get; } = new(0, null, null);
}

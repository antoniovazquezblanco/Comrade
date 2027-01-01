using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using COMrade.Core.Ports;
using COMrade.ViewModels;
using COMrade.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace COMrade.Windowing;

/// <summary>
/// The app's windows. Tabs can be dragged out into a new window or into another window; the port
/// watcher, the port list and the sessions are shared by all of them. The app exits when the last
/// window closes, unless an AI assistant started it (see <see cref="Start"/>).
/// </summary>
public sealed class WindowManager(IServiceProvider services, PortWatcher watcher, PortListViewModel portList)
{
    private readonly List<MainWindow> _windows = [];
    private MainWindow? _lastActive;
    private Window? _keepAlive;
    private bool _background;
    private int _count;
    private int _lastId;

    /// <summary>A window opened or closed. Raised on the UI thread.</summary>
    public event EventHandler? WindowsChanged;

    /// <summary>The last window closed; unless the app runs in the background, it exits next.</summary>
    public event EventHandler? LastWindowClosed;

    /// <summary>The tab being dragged, while a drag is in progress; drags never leave the app.</summary>
    public DeviceTabViewModel? DraggedTab { get; set; }

    /// <summary>The device tabs of every window.</summary>
    public IEnumerable<DeviceTabViewModel> DeviceTabs => _windows.SelectMany(window => window.ViewModel.Tabs.OfType<DeviceTabViewModel>());

    /// <summary>How many windows are open. Unlike the windows themselves, it may be read on any thread.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>The open windows, in the order they opened.</summary>
    public IReadOnlyList<MainWindow> Windows => _windows.ToArray();

    /// <summary>The window where a new tab of an AI assistant opens: the one used last.</summary>
    public MainWindow? AssistantTarget => _lastActive ?? _windows.LastOrDefault();

    /// <summary>The app ends with its last window; an app that an AI assistant started keeps running.</summary>
    public bool QuitsWithLastWindow => !_background;

    /// <summary>
    /// Starts watching ports and opens the first window. An app that an AI assistant started runs
    /// in the background instead: it has no window until an assistant opens a tab (see
    /// <see cref="OpenTab"/>), and closing its last window does not end it.
    /// </summary>
    public void Start(bool background)
    {
        _background = background;
        watcher.Start();
        if (!background)
        {
            OpenWindow().Activate();
            return;
        }

        // WinUI ends the app with its last window, which would drop the assistants when the user
        // closes the one an assistant opened. This one is never shown, and stays until the app exits.
        _keepAlive = new Window();
    }

    /// <summary>Stops watching ports, for the app's exit.</summary>
    public void Stop()
    {
        portList.Dispose();
        watcher.Dispose();
    }

    /// <summary>Opens an empty window, with the same size as <paramref name="like"/> when given.</summary>
    public MainWindow OpenWindow(MainWindow? like = null, PointInt32? position = null)
    {
        var window = ActivatorUtilities.CreateInstance<MainWindow>(services, ActivatorUtilities.CreateInstance<MainViewModel>(services), this);
        if (like is not null)
            window.AppWindow.Resize(like.AppWindow.Size);
        if (position is { } at)
            window.AppWindow.Move(at);

        window.Id = ++_lastId;
        _windows.Add(window);
        Volatile.Write(ref _count, _windows.Count);
        WindowsChanged?.Invoke(this, EventArgs.Empty);
        window.Activated += (_, args) =>
        {
            if (args.WindowActivationState is not WindowActivationState.Deactivated)
                _lastActive = window;
        };
        window.Closed += (_, _) => OnClosed(window);
        return window;
    }

    /// <summary>
    /// The device's tab, for an AI assistant: an existing one stays as it is, a new one opens in the
    /// window <paramref name="windowId"/>, or in the window used last. No window comes to the front,
    /// so the assistant does not take the focus. A COMrade that an assistant started, and that has
    /// no window, opens one, also without activating it: this is when the user first sees it.
    /// </summary>
    public DeviceTabViewModel OpenTab(SerialPortInfo port, int? windowId = null)
    {
        foreach (var window in _windows)
        {
            if (window.ViewModel.FindTab(port.Identity) is { } tab)
                return tab;
        }

        var target = windowId is { } id
            ? _windows.FirstOrDefault(window => window.Id == id) ?? throw new InvalidOperationException($"COMrade has no window {id}.")
            : AssistantTarget ?? (_background ? OpenWindowWithoutFocus() : throw new InvalidOperationException("COMrade has no window open."));
        return target.ViewModel.OpenTab(port);
    }

    /// <summary>Opens an empty window that does not take the focus: for an AI assistant.</summary>
    public MainWindow OpenWindowWithoutFocus()
    {
        var window = OpenWindow();
        window.AppWindow.Show(activateWindow: false);
        return window;
    }

    /// <summary>Selects the tab and brings its window to the front.</summary>
    public void Show(DeviceTabViewModel tab)
    {
        if (WindowOf(tab) is not { } window)
            return;

        window.ViewModel.SelectedTab = tab;
        window.Activate();
    }

    /// <summary>Shows the device's tab if a window already has it; a device has one tab at most.</summary>
    public bool ShowExisting(DeviceIdentity identity)
    {
        foreach (var window in _windows)
        {
            if (window.ViewModel.FindTab(identity) is { } tab)
            {
                window.ViewModel.SelectedTab = tab;
                window.Activate();
                return true;
            }
        }

        return false;
    }

    /// <summary>The window that has the tab, if any.</summary>
    public MainWindow? WindowOf(DeviceTabViewModel tab) => _windows.FirstOrDefault(window => window.ViewModel.Tabs.Contains(tab));

    /// <summary>Moves a tab into another window at the given position; its port stays open.</summary>
    public void Move(DeviceTabViewModel tab, MainWindow to, int index)
    {
        var from = WindowOf(tab);
        if (from is null || from == to)
            return;

        from.ViewModel.Detach(tab);
        to.ViewModel.Attach(tab, index);
        to.Activate();
        CloseIfEmptied(from);
    }

    /// <summary>Moves a tab into a new window, placed at <paramref name="position"/> when given.</summary>
    public void MoveToNewWindow(DeviceTabViewModel tab, PointInt32? position = null)
    {
        var from = WindowOf(tab);
        if (from is null)
            return;

        // Dragging the only tab out of a window just moves the window, as in Windows Terminal.
        if (from.ViewModel.Tabs.Count == 1)
        {
            if (position is { } at)
                from.AppWindow.Move(at);
            return;
        }

        var window = OpenWindow(like: from, position: position);
        from.ViewModel.Detach(tab);
        window.ViewModel.Attach(tab, 0);
        window.Activate();
    }

    // A window whose last tab moved away has nothing left to show.
    private static void CloseIfEmptied(MainWindow window)
    {
        if (window.ViewModel.Tabs.Count == 0)
            window.Close();
    }

    private void OnClosed(MainWindow window)
    {
        _windows.Remove(window);
        Volatile.Write(ref _count, _windows.Count);
        if (_lastActive == window)
            _lastActive = null;
        WindowsChanged?.Invoke(this, EventArgs.Empty);
        if (_windows.Count > 0)
            return;

        DriverHelpWindow.CloseIfOpen();
        LastWindowClosed?.Invoke(this, EventArgs.Empty);
    }
}

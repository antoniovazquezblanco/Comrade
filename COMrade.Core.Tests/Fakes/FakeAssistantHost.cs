using COMrade.Core.Mcp;
using COMrade.Core.Ports;
using COMrade.Core.Serial;
using COMrade.Core.Sessions;
using COMrade.Core.Settings;

namespace COMrade.Core.Tests.Fakes;

/// <summary>COMrade's windows for the tools: tabs over real sessions on the fake driver, in windows.</summary>
internal sealed class FakeAssistantHost(PortList ports, FakeSerialDriver driver, DeviceSettingsStore devices, AppSettingsStore settings) : IAsyncDisposable
{
    private readonly Lock _lock = new();

    // Window 1 is there from the start, as the window of a COMrade the user started.
    private readonly List<FakeWindow> _windows = [new FakeWindow(1)];
    private int _lastWindowId = 1;

    public IReadOnlyList<FakeAssistantTab> Tabs
    {
        get
        {
            lock (_lock)
                return [.. _windows.SelectMany(window => window.Tabs)];
        }
    }

    public IReadOnlyList<FakeWindow> Windows
    {
        get
        {
            lock (_lock)
                return [.. _windows];
        }
    }

    /// <summary>The window new tabs open in unless told otherwise.</summary>
    public int ActiveWindow { get; set; } = 1;

    /// <summary>Closing the only window quits COMrade, as with one that the user started.</summary>
    public bool QuitsWithLastWindow { get; set; }

    public IAssistantHost Host => new Adapter(this);

    /// <summary>Opens a tab as the user would, with the device's remembered settings, in a window (by default the active one).</summary>
    public FakeAssistantTab AddTab(SerialPortInfo port, DeviceSettings? deviceSettings = null, int? window = null)
    {
        deviceSettings ??= devices.Find(port.Identity)?.Settings ?? settings.Current.NewDevice;
        var tab = new FakeAssistantTab(new PortSession(port, deviceSettings.Serial, ports, driver.OpenAsync), deviceSettings);
        lock (_lock)
            (_windows.FirstOrDefault(open => open.Id == (window ?? ActiveWindow)) ?? throw new InvalidOperationException("No such window.")).Tabs.Add(tab);
        return tab;
    }

    public FakeWindow AddWindow()
    {
        lock (_lock)
        {
            var window = new FakeWindow(++_lastWindowId);
            _windows.Add(window);
            return window;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var tab in Tabs)
            await tab.Session.DisposeAsync();
    }

    private AssistantWindow Describe(FakeWindow window) => new(window.Id, $"COMrade window {window.Id}", window.Id == ActiveWindow, [.. window.Tabs]);

    private sealed class Adapter(FakeAssistantHost host) : IAssistantHost
    {
        public Task<IReadOnlyList<IAssistantTab>> GetTabsAsync() => Task.FromResult<IReadOnlyList<IAssistantTab>>(host.Tabs);

        public Task<IReadOnlyList<AssistantWindow>> GetWindowsAsync() =>
            Task.FromResult<IReadOnlyList<AssistantWindow>>([.. host.Windows.Select(host.Describe)]);

        public Task<IAssistantTab> OpenTabAsync(SerialPortInfo port, int? window) => Task.FromResult<IAssistantTab>(
            host.Tabs.FirstOrDefault(tab => tab.Session.Port.Identity.IsSameDeviceAs(port.Identity)) ?? host.AddTab(port, window: window));

        public Task<AssistantWindow> OpenWindowAsync() => Task.FromResult(host.Describe(host.AddWindow()));

        public async Task<WindowClosing> CloseWindowAsync(int window)
        {
            FakeWindow? target;
            lock (host._lock)
            {
                target = host._windows.FirstOrDefault(open => open.Id == window);
                if (target is null)
                    return WindowClosing.NotFound;
                if (host.QuitsWithLastWindow && host._windows.Count == 1)
                    return WindowClosing.OnlyWindow;
                host._windows.Remove(target);
            }

            foreach (var tab in target.Tabs)
                await tab.Session.DisposeAsync();
            return WindowClosing.Closed;
        }

        public Task ShowTabAsync(IAssistantTab tab)
        {
            ((FakeAssistantTab)tab).Shown++;
            return Task.CompletedTask;
        }
    }
}

/// <summary>A window of the fake host and its tabs.</summary>
internal sealed class FakeWindow(int id)
{
    public int Id { get; } = id;

    public List<FakeAssistantTab> Tabs { get; } = [];
}

/// <summary>A device tab that records what the tools asked of it.</summary>
internal sealed class FakeAssistantTab(PortSession session, DeviceSettings settings) : IAssistantTab
{
    public PortSession Session { get; } = session;

    public DeviceSettings Settings { get; private set; } = settings;

    public string? LogPath { get; private set; }

    /// <summary>What local echo showed.</summary>
    public List<string> Echoed { get; } = [];

    public int Shown { get; set; }

    public int Cleared { get; private set; }

    public AssistantStatus AssistantStatus { get; private set; } = AssistantStatus.None;

    public Exception? LogFailure { get; set; }

    public Task OpenAsync() => Session.OpenAsync();

    public async Task<bool> SendAsync(byte[] data, string? typed)
    {
        if (typed is not null && Settings.Terminal.LocalEcho)
            Echoed.Add(typed);
        return await Session.SendAsync(data, TrafficSender.Assistant);
    }

    public async Task<bool> ChangeSettingsAsync(DeviceSettings settings)
    {
        if (settings.Serial != Settings.Serial && !await Session.ApplySettingsAsync(settings.Serial))
            return false;
        Settings = settings;
        return true;
    }

    public Task<bool> SetControlLinesAsync(ControlLines lines) => Session.SetControlLinesAsync(lines);

    public Task ClearAsync()
    {
        Cleared++;
        return Task.CompletedTask;
    }

    public Task<string> StartLogAsync()
    {
        if (LogFailure is not null)
            return Task.FromException<string>(LogFailure);
        LogPath = $@"C:\Logs\{Session.Port.PortName}.log";
        return Task.FromResult(LogPath);
    }

    public Task StopLogAsync()
    {
        LogPath = null;
        return Task.CompletedTask;
    }

    public void ShowAssistantStatus(AssistantStatus status) => AssistantStatus = status;
}

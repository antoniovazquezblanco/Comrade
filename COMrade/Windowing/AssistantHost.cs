using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using COMrade.Core.Mcp;
using COMrade.Core.Ports;
using COMrade.ViewModels;
using Microsoft.UI.Dispatching;

namespace COMrade.Windowing;

/// <summary>
/// COMrade's windows as AI assistants use them. Assistants call from the MCP server's threads;
/// the tabs live on the UI thread, so every call goes there.
/// </summary>
public sealed class AssistantHost(WindowManager windows) : IAssistantHost
{
    // Created on the UI thread, in App.OnLaunched.
    private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();

    public Task<IReadOnlyList<IAssistantTab>> GetTabsAsync() =>
        _ui.InvokeAsync<IReadOnlyList<IAssistantTab>>(() => [.. windows.DeviceTabs]);

    public Task<IReadOnlyList<AssistantWindow>> GetWindowsAsync() =>
        _ui.InvokeAsync<IReadOnlyList<AssistantWindow>>(() => windows.Windows.Select(Describe).ToArray());

    public Task<IAssistantTab> OpenTabAsync(SerialPortInfo port, int? window) =>
        _ui.InvokeAsync<IAssistantTab>(() => windows.OpenTab(port, window));

    public Task<AssistantWindow> OpenWindowAsync() =>
        _ui.InvokeAsync(() => Describe(windows.OpenWindowWithoutFocus()));

    public Task<WindowClosing> CloseWindowAsync(int window) => _ui.InvokeAsync(() =>
    {
        if (windows.Windows.FirstOrDefault(open => open.Id == window) is not { } target)
            return WindowClosing.NotFound;

        // A COMrade the user started quits with its last window, and takes the assistants with it.
        if (windows.QuitsWithLastWindow && windows.Count == 1)
            return WindowClosing.OnlyWindow;

        target.Close();
        return WindowClosing.Closed;
    });

    public Task ShowTabAsync(IAssistantTab tab) =>
        _ui.InvokeAsync(() => windows.Show((DeviceTabViewModel)tab));

    private AssistantWindow Describe(MainWindow window) => new(
        window.Id,
        window.ViewModel.Title,
        window == windows.AssistantTarget,
        window.ViewModel.Tabs.OfType<DeviceTabViewModel>().ToArray());
}

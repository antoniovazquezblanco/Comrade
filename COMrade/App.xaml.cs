using System;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using COMrade.Core.Mcp;
using COMrade.Core.Ports;
using COMrade.Core.Serial;
using COMrade.Core.Sessions;
using COMrade.Core.Settings;
using COMrade.Core.Updates;
using COMrade.ViewModels;
using COMrade.Windowing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace COMrade;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
    }

    public static new App Current => (App)Application.Current;

    public IServiceProvider Services { get; }

    /// <summary>This build's version, for example 0.3.0, or 0.3.1-alpha.0.3 after it.</summary>
    public static ReleaseVersion Version { get; } =
        ReleaseVersion.TryParse(typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? new ReleaseVersion(0, 0, 0);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // An AI assistant's relay started COMrade: no window opens until an assistant needs one.
        var background = McpLaunch.IsAnnounced();

        var windows = Services.GetRequiredService<WindowManager>();
        windows.Start(background);
        // Created here, on the UI thread, where it then does its work.
        Services.GetRequiredService<UpdateService>().Start();

        var mcp = Services.GetRequiredService<McpPipeServer>();
        mcp.Start();
        if (background)
            QuitWhenUnused(windows, mcp);
        else
            // AI assistants are sent away with the last window, which shows their tabs.
            windows.LastWindowClosed += async (_, _) => await ShutDownAsync(windows, mcp);
    }

    // Without windows nobody sees COMrade run, so it may not outlive its use: it quits when it has
    // neither a window nor an assistant (see BackgroundLifetime).
    private void QuitWhenUnused(WindowManager windows, McpPipeServer mcp)
    {
        var ui = DispatcherQueue.GetForCurrentThread();
        bool InUse() => windows.Count > 0 || mcp.Clients > 0;

        var lifetime = new BackgroundLifetime(InUse, () => ui.TryEnqueue(async () =>
        {
            // Used again since: its own check keeps COMrade.
            if (InUse())
                return;

            await ShutDownAsync(windows, mcp);
            Exit();
        }));
        windows.WindowsChanged += (_, _) => lifetime.Check();
        mcp.Changed += (_, _) => lifetime.Check();
        lifetime.Check();
    }

    private static async Task ShutDownAsync(WindowManager windows, McpPipeServer mcp)
    {
        windows.Stop();
        await mcp.DisposeAsync();
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton<PortList>();
        services.AddSingleton<PortWatcher>();
        services.AddSingleton<OpenSerialConnection>(SerialConnection.OpenAsync);
        services.AddSingleton<PortSessions>();
        services.AddSingleton(new DeviceSettingsStore(DeviceSettingsStore.DefaultPath));
        services.AddSingleton(new AppSettingsStore(AppSettingsStore.DefaultPath));
        services.AddSingleton(new UpdateChecker(new HttpClient { Timeout = TimeSpan.FromSeconds(20) }, Version));
        services.AddSingleton<UpdateService>();
        services.AddSingleton<AssistantHost>();
        services.AddSingleton(provider => new McpPipeServer(
            provider.GetRequiredService<AssistantHost>(),
            provider.GetRequiredService<PortList>(),
            provider.GetRequiredService<DeviceSettingsStore>(),
            provider.GetRequiredService<AppSettingsStore>(),
            Version.ToString()));

        services.AddSingleton<PortListViewModel>();

        // One view model per window, created by the window manager.
        services.AddTransient<MainViewModel>();
        services.AddSingleton<WindowManager>();

        return services.BuildServiceProvider();
    }
}

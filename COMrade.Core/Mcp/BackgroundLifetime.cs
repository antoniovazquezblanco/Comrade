namespace COMrade.Core.Mcp;

/// <summary>
/// How long a COMrade that an AI assistant started lives (see <see cref="McpLaunch"/>). It shows no
/// window until an assistant needs one, so nothing tells the user that it runs: it stays while it
/// has a window or an assistant connected, and quits once it has had neither for
/// <see cref="Grace"/>. The wait lets the assistant that started it connect, and a restarted
/// assistant reconnect.
/// </summary>
public sealed class BackgroundLifetime : IDisposable
{
    /// <summary>How long COMrade waits without a window or an assistant before it quits.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    private readonly Func<bool> _inUse;
    private readonly Action _quit;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private ITimer? _timer;
    private bool _disposed;

    /// <param name="inUse">Whether COMrade has a window or an assistant now. Called on any thread.</param>
    /// <param name="quit">Called, on any thread, when <see cref="Grace"/> passed without either.</param>
    public BackgroundLifetime(Func<bool> inUse, Action quit, TimeProvider? time = null)
    {
        _inUse = inUse;
        _quit = quit;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Looks at <c>inUse</c> again: call it when a window or an assistant comes or goes, and once
    /// at the start, so that a COMrade nobody connects to quits as well. Any thread.
    /// </summary>
    public void Check()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            if (_inUse())
            {
                _timer?.Dispose();
                _timer = null;
            }
            else
            {
                _timer ??= _time.CreateTimer(_ => Expire(), null, Grace, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Expire()
    {
        lock (_lock)
        {
            if (_disposed || _timer is null)
                return;

            // An assistant may have connected since the last check: its own check cancels the timer.
            _timer.Dispose();
            _timer = null;
            if (_inUse())
                return;
        }

        _quit();
    }
}

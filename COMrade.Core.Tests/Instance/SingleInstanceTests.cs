using System.Security.AccessControl;
using System.Security.Principal;
using COMrade.Core.Instance;

namespace COMrade.Core.Tests.Instance;

public sealed class SingleInstanceTests : IDisposable
{
    private static readonly TimeSpan NoDelay = TimeSpan.FromMilliseconds(10);

    private readonly string _name = $"COMrade.Tests.{Guid.NewGuid():N}";
    private readonly List<SingleInstance> _started = [];
    private int _requests;
    private bool _opensWindows = true;

    public void Dispose()
    {
        foreach (var instance in _started)
            instance.Dispose();
    }

    [Fact]
    public void The_first_comrade_takes_the_place()
    {
        var first = Start(wantsWindow: true);

        Assert.NotNull(first);
        Assert.Equal(0, _requests);
    }

    [Fact]
    public void A_later_comrade_asks_the_first_for_a_window_and_ends()
    {
        Start(wantsWindow: true);

        var second = Start(wantsWindow: true);

        Assert.Null(second);
        Assert.Equal(1, _requests);
    }

    [Fact]
    public void Each_later_comrade_asks_for_a_window_of_its_own()
    {
        Start(wantsWindow: true);

        Assert.Null(Start(wantsWindow: true));
        Assert.Null(Start(wantsWindow: true));

        Assert.Equal(2, _requests);
    }

    [Fact]
    public void A_comrade_an_assistant_started_ends_without_asking_for_a_window()
    {
        Start(wantsWindow: true);

        var assistants = Start(wantsWindow: false);

        Assert.Null(assistants);
        Assert.Equal(0, _requests);
    }

    [Fact]
    public void A_comrade_that_gets_no_window_runs_on_its_own()
    {
        Start(wantsWindow: true);
        _opensWindows = false;

        var second = Start(wantsWindow: true, attempts: 2);

        // It asked each time, as the first may have been quitting, and then gave up waiting.
        Assert.NotNull(second);
        Assert.Equal(2, _requests);
    }

    [Fact]
    public void The_place_is_free_again_once_its_comrade_gives_it_up()
    {
        var first = Start(wantsWindow: true)!;

        first.Dispose();
        var second = Start(wantsWindow: true);
        var third = Start(wantsWindow: true);

        Assert.NotNull(second);
        Assert.Null(third);
        Assert.Equal(1, _requests);
    }

    [Fact]
    public void A_place_held_by_a_comrade_it_may_not_open_is_left_alone()
    {
        // An elevated COMrade's mutex does not grant the user's unelevated one access.
        using var user = WindowsIdentity.GetCurrent();
        var security = new MutexSecurity();
        security.AddAccessRule(new MutexAccessRule(user.User!, MutexRights.FullControl, AccessControlType.Deny));
        using var held = MutexAcl.Create(initiallyOwned: false, _name, out _, security);
        Assert.Throws<UnauthorizedAccessException>(() => Mutex.OpenExisting(_name));

        var second = Start(wantsWindow: true);

        Assert.NotNull(second);
        Assert.Equal(0, _requests);
    }

    private SingleInstance? Start(bool wantsWindow, int attempts = 1)
    {
        var instance = SingleInstance.Start(wantsWindow, WindowRequested, _name, attempts, NoDelay);
        if (instance is not null)
            _started.Add(instance);
        return instance;
    }

    private Task<bool> WindowRequested()
    {
        Interlocked.Increment(ref _requests);
        return Task.FromResult(_opensWindows);
    }
}

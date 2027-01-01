using COMrade.Core.Mcp;
using Microsoft.Extensions.Time.Testing;

namespace COMrade.Core.Tests.Mcp;

public sealed class BackgroundLifetimeTests : IDisposable
{
    private readonly FakeTimeProvider _time = new();
    private readonly BackgroundLifetime _lifetime;
    private bool _inUse;
    private int _quits;

    public BackgroundLifetimeTests()
    {
        _lifetime = new BackgroundLifetime(() => _inUse, () => _quits++, _time);
    }

    public void Dispose() => _lifetime.Dispose();

    [Fact]
    public void A_comrade_nobody_connects_to_quits_after_the_grace()
    {
        _lifetime.Check();

        _time.Advance(BackgroundLifetime.Grace - TimeSpan.FromSeconds(1));
        Assert.Equal(0, _quits);

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, _quits);
    }

    [Fact]
    public void A_comrade_in_use_stays()
    {
        _inUse = true;
        _lifetime.Check();

        _time.Advance(BackgroundLifetime.Grace * 10);

        Assert.Equal(0, _quits);
    }

    [Fact]
    public void The_last_window_or_assistant_leaving_starts_the_grace()
    {
        _inUse = true;
        _lifetime.Check();
        _time.Advance(TimeSpan.FromMinutes(10));

        _inUse = false;
        _lifetime.Check();
        _time.Advance(BackgroundLifetime.Grace);

        Assert.Equal(1, _quits);
    }

    [Fact]
    public void An_assistant_connecting_within_the_grace_keeps_comrade()
    {
        _lifetime.Check();
        _time.Advance(BackgroundLifetime.Grace - TimeSpan.FromSeconds(1));

        _inUse = true;
        _lifetime.Check();
        _time.Advance(BackgroundLifetime.Grace * 2);

        Assert.Equal(0, _quits);
    }

    [Fact]
    public void Use_that_comes_and_goes_within_the_grace_does_not_restart_it()
    {
        _lifetime.Check();
        _time.Advance(TimeSpan.FromSeconds(20));

        // Idle again at once: the wait that started first is the one that counts.
        _inUse = true;
        _lifetime.Check();
        _inUse = false;
        _lifetime.Check();
        _time.Advance(BackgroundLifetime.Grace);

        Assert.Equal(1, _quits);
    }

    [Fact]
    public void Use_nobody_announced_still_keeps_comrade_when_the_grace_ends()
    {
        _lifetime.Check();

        // An assistant connected without its check being seen yet: the grace looks again before it quits.
        _inUse = true;
        _time.Advance(BackgroundLifetime.Grace);

        Assert.Equal(0, _quits);
    }

    [Fact]
    public void Checking_an_idle_comrade_again_does_not_extend_the_grace()
    {
        _lifetime.Check();
        _time.Advance(TimeSpan.FromSeconds(20));

        _lifetime.Check();
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(1, _quits);
    }

    [Fact]
    public void A_comrade_that_stayed_quits_the_next_time_it_is_idle()
    {
        _lifetime.Check();
        _inUse = true;
        _time.Advance(BackgroundLifetime.Grace);

        _inUse = false;
        _lifetime.Check();
        _time.Advance(BackgroundLifetime.Grace);

        Assert.Equal(1, _quits);
    }

    [Fact]
    public void A_disposed_lifetime_never_quits()
    {
        _lifetime.Check();

        _lifetime.Dispose();
        _time.Advance(BackgroundLifetime.Grace * 2);
        _lifetime.Check();
        _time.Advance(BackgroundLifetime.Grace * 2);

        Assert.Equal(0, _quits);
    }
}

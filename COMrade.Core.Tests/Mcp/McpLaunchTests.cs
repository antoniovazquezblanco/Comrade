using System.Security.AccessControl;
using System.Security.Principal;
using COMrade.Core.Mcp;

namespace COMrade.Core.Tests.Mcp;

public sealed class McpLaunchTests
{
    private readonly string _name = $"COMrade.Tests.{Guid.NewGuid():N}";

    [Fact]
    public void A_comrade_started_by_nobody_has_no_announcement()
    {
        Assert.False(McpLaunch.IsAnnounced(_name));
    }

    [Fact]
    public void A_comrade_started_while_a_relay_waits_sees_its_announcement()
    {
        using var relay = McpLaunch.Announce(_name);

        Assert.True(McpLaunch.IsAnnounced(_name));
    }

    [Fact]
    public void The_announcement_ends_when_the_relay_stops_waiting()
    {
        McpLaunch.Announce(_name).Dispose();

        Assert.False(McpLaunch.IsAnnounced(_name));
    }

    [Fact]
    public void Every_comrade_started_during_the_wait_sees_it()
    {
        using var relay = McpLaunch.Announce(_name);

        Assert.True(McpLaunch.IsAnnounced(_name));
        Assert.True(McpLaunch.IsAnnounced(_name));
    }

    [Fact]
    public void Two_relays_waiting_at_once_announce_until_both_stopped()
    {
        var first = McpLaunch.Announce(_name);
        var second = McpLaunch.Announce(_name);

        first.Dispose();
        Assert.True(McpLaunch.IsAnnounced(_name));

        second.Dispose();
        Assert.False(McpLaunch.IsAnnounced(_name));
    }

    [Fact]
    public void An_announcement_comrade_may_not_open_still_counts()
    {
        // An elevated relay's event does not grant the user's unelevated COMrade access.
        using var user = WindowsIdentity.GetCurrent();
        var security = new EventWaitHandleSecurity();
        security.AddAccessRule(new EventWaitHandleAccessRule(user.User!, EventWaitHandleRights.FullControl, AccessControlType.Deny));
        using var relay = EventWaitHandleAcl.Create(initialState: true, EventResetMode.ManualReset, _name, out _, security);
        Assert.Throws<UnauthorizedAccessException>(() => EventWaitHandle.OpenExisting(_name));

        Assert.True(McpLaunch.IsAnnounced(_name));
    }
}

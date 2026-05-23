using Launcher.Infrastructure.Game;

namespace Launcher.Tests.Infrastructure;

public sealed class GameLaunchSessionTrackerTests
{
    [Fact]
    public void TryRegisterRejectsThirdRunningInstance()
    {
        var tracker = new GameLaunchSessionTracker(maxRunningInstances: 2);

        Assert.True(tracker.TryRegister("account:1", "First", "pipe-1", out _));
        Assert.True(tracker.TryRegister("account:2", "Second", "pipe-2", out _));

        var registered = tracker.TryRegister("account:3", "Third", "pipe-3", out var error);

        Assert.False(registered);
        Assert.Equal(GameLaunchSessionError.InstanceLimitReached, error);
    }

    [Fact]
    public void TryRegisterRejectsDuplicateRunningAccount()
    {
        var tracker = new GameLaunchSessionTracker(maxRunningInstances: 2);

        Assert.True(tracker.TryRegister("account:1", "First", "pipe-1", out _));

        var registered = tracker.TryRegister("account:1", "First", "pipe-2", out var error);

        Assert.False(registered);
        Assert.Equal(GameLaunchSessionError.AccountAlreadyRunning, error);
    }

    [Fact]
    public void RemoveByPipeUnlocksOnlyThatAccount()
    {
        var tracker = new GameLaunchSessionTracker(maxRunningInstances: 2);

        Assert.True(tracker.TryRegister("account:1", "First", "pipe-1", out _));
        Assert.True(tracker.TryRegister("account:2", "Second", "pipe-2", out _));

        Assert.True(tracker.RemovePipe("pipe-1"));

        Assert.False(tracker.IsAccountRunning("account:1"));
        Assert.True(tracker.IsAccountRunning("account:2"));
        Assert.Equal(1, tracker.RunningCount);
    }
}

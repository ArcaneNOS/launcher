using System.IO.Pipes;
using Launcher.Infrastructure.Game;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Tests.Infrastructure;

public sealed class GameClientLifetimePipeMonitorTests
{
    [Fact]
    public async Task WatchReportsClosedWhenClientPipeDisconnects()
    {
        var monitor = new GameClientLifetimePipeMonitor(
            NullLogger<GameClientLifetimePipeMonitor>.Instance);
        var pipeName = monitor.CreatePipeName("account:1");
        var closedPipe = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        using var lease = monitor.Watch(pipeName, pipe => closedPipe.TrySetResult(pipe));
        await using (var client = new NamedPipeClientStream(
                         ".",
                         pipeName,
                         PipeDirection.InOut,
                         PipeOptions.Asynchronous))
        {
            await client.ConnectAsync(5000);
        }

        var closed = await closedPipe.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(pipeName, closed);
        Assert.Equal(pipeName, lease.PipeName);
    }
}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using System.Collections.Concurrent;

namespace Moonglade.BackgroundServices.Tests;

public class CannonServiceTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private readonly Mock<ILogger<CannonService>> _logger = new();
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddScoped(_ => new WorkItemScope())
        .BuildServiceProvider();

    [Fact]
    public async Task FireAsync_WithException_LogsError()
    {
        using var service = CreateService();
        var expectedException = new InvalidOperationException("Test exception");
        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.FireAsync<WorkItemScope>(_ => Task.FromException(expectedException));
        service.FireAsync<WorkItemScope>(_ =>
        {
            processed.SetResult();
            return Task.CompletedTask;
        });

        await RunUntilAsync(service, processed.Task);

        _logger.Verify(
            x => x.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v != null && (v.ToString() ?? string.Empty).Contains("Error executing background work item")),
                expectedException,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task FireAsync_WithExceptionAndHandler_CallsHandler()
    {
        using var service = CreateService();
        var expectedException = new InvalidOperationException("Test exception");
        var caught = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.FireAsync<WorkItemScope>(_ => Task.FromException(expectedException), caught.SetResult);

        await RunUntilAsync(service, caught.Task);

        Assert.Same(expectedException, await caught.Task);
    }

    [Fact]
    public async Task FireAsync_MultipleWorkItems_ExecutesAllSequentially()
    {
        using var service = CreateService();
        var executionOrder = new ConcurrentQueue<int>();
        var lastExecuted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        foreach (var item in new[] { 1, 2, 3 })
        {
            service.FireAsync<WorkItemScope>(_ =>
            {
                executionOrder.Enqueue(item);
                if (item == 3) lastExecuted.SetResult();
                return Task.CompletedTask;
            });
        }

        await RunUntilAsync(service, lastExecuted.Task);

        Assert.Equal([1, 2, 3], executionOrder.ToArray());
    }

    [Fact]
    public void FireAsync_WhenQueueIsFull_LogsWarningAndRejectsAdditionalWork()
    {
        using var service = CreateService(new CannonServiceOptions { QueueCapacity = 1 });

        service.FireAsync<WorkItemScope>(_ => Task.CompletedTask);
        service.FireAsync<WorkItemScope>(_ => Task.CompletedTask);

        _logger.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v != null && (v.ToString() ?? string.Empty).Contains("queue is full or stopping")),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task StopAsync_CompletesQueueWriter_AndDrainsRemainingItems()
    {
        var ct = TestContext.Current.CancellationToken;
        using var service = CreateService();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingExecuted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateWorkExecuted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.FireAsync<WorkItemScope>(async _ =>
        {
            firstStarted.SetResult();
            await releaseFirst.Task;
        });
        service.FireAsync<WorkItemScope>(_ =>
        {
            pendingExecuted.SetResult();
            return Task.CompletedTask;
        });

        await service.StartAsync(ct);
        Task? stopping = null;
        try
        {
            await firstStarted.Task.WaitAsync(Timeout, ct);

            stopping = service.StopAsync(CancellationToken.None);
            Assert.False(stopping.IsCompleted);
            Assert.False(pendingExecuted.Task.IsCompleted);
            service.FireAsync<WorkItemScope>(_ =>
            {
                lateWorkExecuted.SetResult();
                return Task.CompletedTask;
            });
        }
        finally
        {
            releaseFirst.SetResult();
            await (stopping ?? service.StopAsync(CancellationToken.None)).WaitAsync(Timeout, CancellationToken.None);
        }

        Assert.True(pendingExecuted.Task.IsCompletedSuccessfully);
        Assert.False(lateWorkExecuted.Task.IsCompleted);
    }

    [Fact]
    public async Task FireAsync_CreatesNewScope_ForEachWorkItem()
    {
        using var service = CreateService();
        var first = new TaskCompletionSource<WorkItemScope>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<WorkItemScope>(TaskCreationOptions.RunContinuationsAsynchronously);
        foreach (var observed in new[] { first, second })
        {
            service.FireAsync<WorkItemScope>(scope =>
            {
                observed.SetResult(scope);
                return Task.CompletedTask;
            });
        }

        await RunUntilAsync(service, Task.WhenAll(first.Task, second.Task));

        var firstScope = await first.Task;
        var secondScope = await second.Task;
        Assert.NotSame(firstScope, secondScope);
        Assert.True(firstScope.IsDisposed);
        Assert.True(secondScope.IsDisposed);
    }

    private CannonService CreateService(CannonServiceOptions? options = null) =>
        new(_logger.Object, _services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(options ?? new CannonServiceOptions()));

    private static async Task RunUntilAsync(CannonService service, Task completed)
    {
        var ct = TestContext.Current.CancellationToken;
        await service.StartAsync(ct);
        try
        {
            await completed.WaitAsync(Timeout, ct);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None).WaitAsync(Timeout, CancellationToken.None);
        }
    }

    public void Dispose() => _services.Dispose();

    private sealed class WorkItemScope : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}

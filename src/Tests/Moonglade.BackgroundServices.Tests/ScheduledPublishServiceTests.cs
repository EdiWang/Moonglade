using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moonglade.Features.Post;
using Moq;

namespace Moonglade.BackgroundServices.Tests;

public partial class ScheduledPublishServiceTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public Task ScheduledTime_DispatchesOnlyAfterTheInjectedTimerElapses(int minutes) =>
        CheckTimerAsync(TimeSpan.FromMinutes(minutes), TimeSpan.FromMinutes(minutes), dispatch: true);

    [Theory]
    [InlineData(301)]
    [InlineData(60 * 24 * 60 * 60)]
    public Task FarFuture_CappedTimerRequeriesWithoutDispatch(int seconds) =>
        CheckTimerAsync(TimeSpan.FromSeconds(seconds), TimeSpan.FromMinutes(5), dispatch: false);

    private static async Task CheckTimerAsync(TimeSpan untilDue, TimeSpan wait, bool dispatch)
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var timer = new TaskCompletionSource<(TimerCallback Callback, object? State, TimeSpan Delay)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new Mock<TimeProvider>();
        clock.Setup(provider => provider.GetUtcNow()).Returns(() => now);
        clock.Setup(provider => provider.CreateTimer(It.IsAny<TimerCallback>(), It.IsAny<object?>(),
                It.IsAny<TimeSpan>(), Timeout.InfiniteTimeSpan))
            .Returns((TimerCallback callback, object? state, TimeSpan delay, TimeSpan _) =>
            {
                timer.TrySetResult((callback, state, delay));
                return Mock.Of<ITimer>();
            });

        var rechecked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queries = new Mock<IQueryMediator>();
        queries.SetupSequence(m => m.QueryAsync(It.IsAny<GetNextScheduledPostTimeQuery>(), It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(now.Add(untilDue).UtcDateTime)
            .Returns(() =>
            {
                rechecked.TrySetResult();
                return Task.FromResult<DateTime?>(null);
            });
        var commands = new Mock<ICommandMediator>();
        commands.Setup(m => m.SendAsync(It.IsAny<PublishScheduledPostCommand>(), It.IsAny<CommandMediationSettings>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var logger = new SchedulerLogger();
        using var services = Services(queries.Object, commands.Object);
        using var worker = new ScheduledPublishService(services, logger, new ScheduledPublishWakeUp(), clock.Object);
        await worker.StartAsync(ct);
        try
        {
            var (callback, state, delay) = await timer.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.Equal(wait, delay);
            Assert.Empty(commands.Invocations);

            now = now.Add(delay);
            callback(state);

            await rechecked.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            if (!dispatch)
            {
                Assert.Empty(commands.Invocations);
                return;
            }

            var outcome = await logger.Outcome.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.Equal(1, outcome.Count);
            Assert.Null(outcome.Failure);
        }
        finally
        {
            await worker.StopAsync(ct);
        }
    }

    [Fact]
    public async Task WakeWhileWaiting_RechecksFutureScheduleWithoutPublishingEarly()
    {
        var rechecked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queries = new Mock<IQueryMediator>();
        queries.SetupSequence(m => m.QueryAsync(It.IsAny<GetNextScheduledPostTimeQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DateTime.UtcNow.AddHours(1))
            .Returns(() =>
            {
                rechecked.TrySetResult();
                return Task.FromResult<DateTime?>(null);
            });
        var commands = new Mock<ICommandMediator>();
        var logger = new SchedulerLogger();
        var wakeUp = new ScheduledPublishWakeUp();
        using var services = Services(queries.Object, commands.Object);
        using var worker = new ScheduledPublishService(services, logger, wakeUp, TimeProvider.System);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            await logger.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            wakeUp.WakeUp();
            await rechecked.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Empty(commands.Invocations);
            Assert.False(worker.ExecuteTask!.IsCompleted);
        }
        finally
        {
            await worker.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task WakeWhileIdle_PublishesDueWorkWithoutFiveMinuteDelay()
    {
        var queries = new Mock<IQueryMediator>();
        queries.SetupSequence(m => m.QueryAsync(It.IsAny<GetNextScheduledPostTimeQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime?)null)
            .ReturnsAsync(DateTime.UtcNow.AddMinutes(-1))
            .ReturnsAsync((DateTime?)null);
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commands = new Mock<ICommandMediator>();
        commands.Setup(m => m.SendAsync(It.IsAny<PublishScheduledPostCommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                published.TrySetResult();
                return Task.FromResult(1);
            });
        var logger = new SchedulerLogger();
        var wakeUp = new ScheduledPublishWakeUp();
        using var services = Services(queries.Object, commands.Object);
        using var worker = new ScheduledPublishService(services, logger, wakeUp, TimeProvider.System);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            await logger.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            wakeUp.WakeUp();
            await published.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.False(worker.ExecuteTask!.IsCompleted);
        }
        finally
        {
            await worker.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private static ServiceProvider Services(IQueryMediator queries, ICommandMediator commands) => new ServiceCollection()
        .AddSingleton(queries).AddSingleton(commands).BuildServiceProvider();

    [Fact]
    public async Task WakeAfterDispatch_DoesNotCancelPublicationAlreadyRunning()
    {
        var queries = new Mock<IQueryMediator>();
        queries.SetupSequence(m => m.QueryAsync(It.IsAny<GetNextScheduledPostTimeQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DateTime.UtcNow.AddMinutes(-1))
            .ReturnsAsync((DateTime?)null);
        var dispatched = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var commands = new Mock<ICommandMediator>();
        commands.Setup(m => m.SendAsync(It.IsAny<PublishScheduledPostCommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .Returns((PublishScheduledPostCommand _, CommandMediationSettings _, CancellationToken ct) =>
            {
                dispatched.TrySetResult(ct);
                return finish.Task;
            });
        var logger = new SchedulerLogger();
        var wakeUp = new ScheduledPublishWakeUp();
        using var services = Services(queries.Object, commands.Object);
        using var worker = new ScheduledPublishService(services, logger, wakeUp, TimeProvider.System);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var token = await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            wakeUp.WakeUp();
            Assert.False(token.IsCancellationRequested);
            finish.SetResult(1);
            var outcome = await logger.Outcome.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal(1, outcome.Count);
        }
        finally
        {
            finish.TrySetResult(0);
            await worker.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private sealed class SchedulerLogger : ILogger<ScheduledPublishService>
    {
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<(int? Count, Exception? Failure)> Outcome { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (message.StartsWith("Next scheduled publish check in", StringComparison.Ordinal)) Waiting.TrySetResult();
            if (message.StartsWith("Published ", StringComparison.Ordinal))
            {
                if (state is IEnumerable<KeyValuePair<string, object?>> fields)
                    Outcome.TrySetResult(((int)fields.Single(field => field.Key == "Count").Value!, null));
            }
            if (message.StartsWith("Error in ScheduledPublishService.", StringComparison.Ordinal))
                Outcome.TrySetResult((null, exception));
        }
    }
}

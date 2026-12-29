using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTaan.GameServer.Rankings;

namespace OpenTaan.Tests.GameServer;

/// <summary>When the ranking is updated: on the host's clock, at a start, and after an update that failed.</summary>
public sealed class RankingUpdatesTests
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AServerThatStartsAsksForTheLastUpdateDueAndThenForOneEveryHourOnTheHour()
    {
        var time = At(12, 34);
        await using var updates = await RunningAsync(time);

        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());
        await updates.PassAsync(TimeSpan.FromMinutes(25));
        updates.Store.AssertNotAsked();

        await updates.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(Utc(13, 0), await updates.Store.AskedAsync());
        await updates.PassAsync(Hour);
        Assert.Equal(Utc(14, 0), await updates.Store.AskedAsync());
        updates.Store.AssertNotAsked();
    }

    [Fact]
    public async Task AServerThatStartsOnTheHourAsksForTheUpdateOfThatHour()
    {
        await using var updates = await RunningAsync(At(12, 0));

        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());
        await updates.PassAsync(Hour);
        Assert.Equal(Utc(13, 0), await updates.Store.AskedAsync());
    }

    [Fact]
    public async Task AnUpdateAnotherServerMadeIsNotAskedForAgain()
    {
        await using var updates = await RunningAsync(At(12, 34), store => store.Then(() => false));

        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());
        await updates.PassAsync(TimeSpan.FromMinutes(25));
        updates.Store.AssertNotAsked();
        Assert.Empty(updates.Log.Lines);
    }

    [Theory]
    [InlineData("01:00:00", 5.5, 12, 34, 12, 30)]
    [InlineData("00:15:00", 0, 12, 34, 12, 30)]
    [InlineData("06:00:00", 7, 12, 34, 11, 0)]
    [InlineData("1.00:00:00", 7, 18, 0, 17, 0)]
    public async Task IntervalsAreCountedFromMidnightOnTheHostsClock(string every, double zone, int hour, int minute, int dueHour, int dueMinute)
    {
        var interval = TimeSpan.Parse(every, System.Globalization.CultureInfo.InvariantCulture);
        var time = At(hour, minute, zone);
        await using var updates = await RunningAsync(time, every: interval);

        Assert.Equal(Utc(dueHour, dueMinute), await updates.Store.AskedAsync());
        await updates.PassAsync(interval);
        Assert.Equal(Utc(dueHour, dueMinute) + interval, await updates.Store.AskedAsync());
    }

    [Fact]
    public async Task AnUpdateThatFailsIsLoggedAndTriedAgainAMinuteLater()
    {
        await using var updates = await RunningAsync(At(12, 34), store => store
            .ThenFails("The first is lost")
            .ThenFails("The second is lost"));

        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());
        await updates.PassAsync(TimeSpan.FromSeconds(59));
        updates.Store.AssertNotAsked();
        await updates.PassAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());
        await updates.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());

        // Made at last, so the next one is that of the next hour.
        await updates.PassAsync(TimeSpan.FromMinutes(23));
        updates.Store.AssertNotAsked();
        await updates.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(Utc(13, 0), await updates.Store.AskedAsync());
        Assert.Equal([LogLevel.Error, LogLevel.Error, LogLevel.Information, LogLevel.Information], await updates.LevelsAsync(4));
        Assert.Equal(["The first is lost", "The second is lost"], updates.Log.Lines.Select(line => line.Exception?.Message).OfType<string>());
    }

    [Fact]
    public async Task AnUpdateStillFailingAsTheNextIsDueGivesWayToThatOne()
    {
        await using var updates = await RunningAsync(At(12, 59, seconds: 30), store => store.ThenFails("Lost"));

        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());
        await updates.PassAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(Utc(13, 0), await updates.Store.AskedAsync());
    }

    [Fact]
    public async Task AnUpdateThatTakesPastTheNextIsFollowedAtOnceByTheLastOneDue()
    {
        var made = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var time = At(12, 34);
        await using var updates = await RunningAsync(time, store => store.Then(() => made.Task));
        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());

        time.Advance(TimeSpan.FromHours(2.5));
        updates.Store.AssertNotAsked();
        made.SetResult(true);

        Assert.Equal(Utc(15, 0), await updates.Store.AskedAsync());
    }

    [Fact]
    public async Task AsTheClocksGoBackEveryHourStillHasOneUpdate()
    {
        // At 06:00 UTC, 2 in the morning becomes 1 again.
        var zone = TimeZoneInfo.CreateCustomTimeZone("Changing", TimeSpan.FromHours(-5), "Changing", "Winter", "Summer",
            [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), Hour,
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 1, 2),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 1, 16))]);
        var time = new ManualTime { Zone = zone };
        time.Advance(new DateTimeOffset(2026, 1, 16, 4, 30, 0, TimeSpan.Zero) - time.GetUtcNow());
        Assert.NotEqual(zone.GetUtcOffset(time.GetUtcNow()), zone.GetUtcOffset(time.GetUtcNow().AddHours(3)));
        await using var updates = await RunningAsync(time);

        for (var hour = 4; hour < 9; hour++)
        {
            Assert.Equal(new DateTimeOffset(2026, 1, 16, hour, 0, 0, TimeSpan.Zero), await updates.Store.AskedAsync());
            await updates.PassAsync(Hour);
        }
    }

    [Fact]
    public async Task AServerThatStopsCancelsTheUpdateUnderWayAndLogsNoFailure()
    {
        var updates = await RunningAsync(At(12, 34), store => store.ThenWaitsUntilCancelled());
        Assert.Equal(Utc(12, 0), await updates.Store.AskedAsync());

        await updates.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), Cancel);

        Assert.True(updates.Store.WasCancelled);
        Assert.Empty(updates.Log.Lines);
    }

    [Fact]
    public void TheShippedSettingIsEveryHour()
    {
        var shipped = Bound(null);

        Assert.Equal(Hour, shipped.UpdateEvery);
        Assert.True(new RankingOptionsValidation().Validate(null, shipped).Succeeded);
    }

    [Theory]
    [InlineData("00:01:00", true)]
    [InlineData("00:15:00", true)]
    [InlineData("08:00:00", true)]
    [InlineData("1.00:00:00", true)]
    [InlineData("00:00:00", false)]
    [InlineData("-01:00:00", false)]
    [InlineData("00:00:30", false)]
    [InlineData("07:00:00", false)]
    [InlineData("2.00:00:00", false)]
    [InlineData("24:00:00", false)]
    public void OnlyAnIntervalADayHoldsAWholeNumberOfIsTaken(string every, bool isTaken)
    {
        // "24:00:00" is read as 24 days, not hours.
        var result = new RankingOptionsValidation().Validate(null, Bound(every));

        Assert.Equal(isTaken, result.Succeeded);
        if (!isTaken)
        {
            Assert.Contains("Ranking:UpdateEvery", result.FailureMessage, StringComparison.Ordinal);
        }
    }

    // The setting as the server binds it: the one it ships with, or one a host gave over it.
    private static RankingOptions Bound(string? every) => new ConfigurationBuilder()
        .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false)
        .AddInMemoryCollection(every is null ? [] : [new("Ranking:UpdateEvery", every)])
        .Build()
        .GetSection(RankingOptions.Section)
        .Get<RankingOptions>()!;

    private static DateTimeOffset Utc(int hour, int minute) => new(2026, 1, 15, hour, minute, 0, TimeSpan.Zero);

    // A clock at a time of that day in UTC, on a host some hours ahead of it.
    private static ManualTime At(int hour, int minute, double zone = 0, int seconds = 0)
    {
        var time = new ManualTime { Zone = TimeZoneInfo.CreateCustomTimeZone($"Host{zone}", TimeSpan.FromHours(zone), null, null) };
        time.Advance(Utc(hour, minute).AddSeconds(seconds) - time.GetUtcNow());
        return time;
    }

    private static async Task<Running> RunningAsync(ManualTime time, Action<ScriptedRankings>? script = null, TimeSpan? every = null)
    {
        var store = new ScriptedRankings();
        script?.Invoke(store);
        var log = new ListLogger();
        var updates = new RankingUpdates(store, Options.Create(new RankingOptions { UpdateEvery = every ?? Hour }), time, log);
        await updates.StartAsync(Cancel);
        return new Running(updates, store, log, time);
    }

    private sealed record Running(RankingUpdates Updates, ScriptedRankings Store, ListLogger Log, ManualTime Time) : IAsyncDisposable
    {
        // Lets time pass once the server waits for it.
        public async Task PassAsync(TimeSpan elapsed)
        {
            await UntilAsync(() => Time.Pending > 0);
            Time.Advance(elapsed);
        }

        public async Task<LogLevel[]> LevelsAsync(int count)
        {
            await UntilAsync(() => Log.Lines.Count >= count);
            return [.. Log.Lines.Select(line => line.Level)];
        }

        public async ValueTask DisposeAsync()
        {
            await Updates.StopAsync(CancellationToken.None);
            Updates.Dispose();
        }

        private static async Task UntilAsync(Func<bool> isSo)
        {
            for (var tries = 0; !isSo(); tries++)
            {
                Assert.True(tries < 2_000, "The server never came to wait");
                await Task.Delay(5, Cancel);
            }
        }
    }

    // Records when each update asked for was due, and answers as a test says, or that it made it.
    private sealed class ScriptedRankings : IRankingStore
    {
        private readonly Channel<DateTimeOffset> _asked = Channel.CreateUnbounded<DateTimeOffset>();
        private readonly ConcurrentQueue<Func<CancellationToken, Task<bool>>> _answers = new();

        public bool WasCancelled { get; private set; }

        public ScriptedRankings Then(Func<bool> answer) => Then(() => Task.FromResult(answer()));

        public ScriptedRankings Then(Func<Task<bool>> answer)
        {
            _answers.Enqueue(_ => answer());
            return this;
        }

        public ScriptedRankings ThenFails(string message) => Then(() => Task.FromException<bool>(new InvalidOperationException(message)));

        public void ThenWaitsUntilCancelled() => _answers.Enqueue(async cancellationToken =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
                throw;
            }
        });

        public async Task<DateTimeOffset> AskedAsync() =>
            await _asked.Reader.ReadAsync(Cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(10), Cancel);

        public void AssertNotAsked() => Assert.False(_asked.Reader.TryRead(out var due), $"Asked for the update due at {due:u}");

        public async ValueTask<bool> UpdateAsync(DateTimeOffset due, CancellationToken cancellationToken)
        {
            _asked.Writer.TryWrite(due);
            return !_answers.TryDequeue(out var answer) || await answer(cancellationToken);
        }

        public ValueTask<RankingPage> PageAsync(uint page, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<RankedCharacter?> FindAsync(uint characterId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<RankedCharacter?> FindByNameAsync(string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<RankedCharacter?> FindByPlaceAsync(uint place, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class ListLogger : ILogger<RankingUpdates>
    {
        public ConcurrentQueue<(LogLevel Level, Exception? Exception)> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue((logLevel, exception));
    }
}

using System.Collections.Concurrent;
using System.Globalization;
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
    [InlineData("1.00:00:00", "03:00", 7, 12, 34, "14 20:00")]
    [InlineData("1.00:00:00", "03:00", 7, 20, 0, "15 20:00")]
    [InlineData("1.00:00:00", "00:00", 7, 18, 0, "15 17:00")]
    [InlineData("01:00:00", "03:00", 5.5, 12, 34, "15 12:30")]
    [InlineData("00:15:00", "03:00", 0, 12, 34, "15 12:30")]
    [InlineData("06:00:00", "00:00", 7, 12, 34, "15 11:00")]
    [InlineData("06:00:00", "15:00", 7, 12, 34, "15 08:00")]
    public async Task UpdatesAreCountedFromTheirTimeOnTheHostsClock(string every, string at, double zone, int hour, int minute, string due)
    {
        var first = DateTimeOffset.ParseExact($"2026-01-{due}Z", "yyyy-MM-dd HH:mmK", CultureInfo.InvariantCulture);
        var interval = TimeSpan.Parse(every, CultureInfo.InvariantCulture);
        await using var updates = await RunningAsync(At(hour, minute, zone, seconds: 20), every: interval, at: at);

        Assert.Equal(first, await updates.Store.AskedAsync());
        await updates.PassAsync(first + interval - Utc(hour, minute) - TimeSpan.FromSeconds(21));
        updates.Store.AssertNotAsked();
        await updates.PassAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(first + interval, await updates.Store.AskedAsync());
    }

    [Fact]
    public async Task AnUpdateAComputerSleptThroughIsMadeWithinAMinuteOfItsWaking()
    {
        // It is half past two in the morning.
        var time = At(19, 30, zone: 7);
        await using var updates = await RunningAsync(time, every: TimeSpan.FromDays(1), at: "03:00");
        Assert.Equal(Utc(20, 0).AddDays(-1), await updates.Store.AskedAsync());
        await updates.PassAsync(TimeSpan.FromSeconds(90));

        time.Sleep(TimeSpan.FromHours(6));
        await updates.PassAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(Utc(20, 0), await updates.Store.AskedAsync());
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
    public void TheShippedSettingIsOnceADayAtThreeInTheMorningAsTheClientSays()
    {
        var shipped = Bound();

        Assert.Equal(TimeSpan.FromDays(1), shipped.UpdateEvery);
        Assert.Equal(new TimeOnly(3, 0), shipped.UpdateAt);
        Assert.True(new RankingOptionsValidation().Validate(null, shipped).Succeeded);
    }

    [Fact]
    public void EveryHourTakesOnlyTheOneSetting()
    {
        var hourly = Bound(("UpdateEvery", "01:00:00"));

        Assert.True(new RankingOptionsValidation().Validate(null, hourly).Succeeded);
        Assert.Equal((Utc(12, 0), Utc(13, 0)), RankingTimes.Around(Utc(12, 34), hourly, TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData("24:00")]
    [InlineData("3 o'clock")]
    [InlineData("1.03:00:00")]
    public void WhatIsNoTimeOfDayIsRefusedByItsName(string at)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Bound(("UpdateAt", at)));

        Assert.Contains("Ranking:UpdateAt", refused.Message, StringComparison.Ordinal);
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
        var result = new RankingOptionsValidation().Validate(null, Bound(("UpdateEvery", every)));

        Assert.Equal(isTaken, result.Succeeded);
        if (!isTaken)
        {
            Assert.Contains("Ranking:UpdateEvery", result.FailureMessage, StringComparison.Ordinal);
        }
    }

    // The settings as the server binds them: those it ships with, and what a host gave over them.
    private static RankingOptions Bound(params (string Name, string Value)[] given) => new ConfigurationBuilder()
        .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false)
        .AddInMemoryCollection(given.Select(setting => KeyValuePair.Create($"Ranking:{setting.Name}", (string?)setting.Value)))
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

    // A server that updates the ranking every hour, unless a test says otherwise.
    private static async Task<Running> RunningAsync(
        ManualTime time, Action<ScriptedRankings>? script = null, TimeSpan? every = null, string at = "03:00")
    {
        var store = new ScriptedRankings();
        script?.Invoke(store);
        var log = new ListLogger();
        var options = new RankingOptions { UpdateEvery = every ?? Hour, UpdateAt = TimeOnly.Parse(at, CultureInfo.InvariantCulture) };
        var updates = new RankingUpdates(store, Options.Create(options), time, log);
        await updates.StartAsync(Cancel);
        return new Running(updates, store, log, time);
    }

    private sealed record Running(RankingUpdates Updates, ScriptedRankings Store, ListLogger Log, ManualTime Time) : IAsyncDisposable
    {
        // Lets time pass as the server waits for it, from the end of one wait to that of the next.
        public async Task PassAsync(TimeSpan elapsed)
        {
            for (var left = elapsed; left > TimeSpan.Zero;)
            {
                await UntilAsync(() => Time.Pending > 0);
                var step = left < Time.UntilNext ? left : Time.UntilNext;
                Time.Advance(step);
                left -= step;
            }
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

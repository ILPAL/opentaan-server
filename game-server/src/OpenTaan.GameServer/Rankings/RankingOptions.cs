using Microsoft.Extensions.Options;

namespace OpenTaan.GameServer.Rankings;

/// <summary>Settings bound from the <c>Ranking</c> configuration section.</summary>
/// <remarks>
/// The client's ranking page says that characters are ranked at 3 in the morning every day,
/// whatever is set here. The settings the server ships with do just that.
/// </remarks>
public sealed class RankingOptions
{
    public const string Section = "Ranking";

    /// <summary>The shortest time <see cref="UpdateEvery"/> may be: each update ranks every character there is.</summary>
    public static readonly TimeSpan ShortestInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How often the characters are ranked again: once a day, or every hour, or any other
    /// time a day holds a whole number of.
    /// </summary>
    public TimeSpan UpdateEvery { get; set; }

    /// <summary>
    /// A time of day the characters are ranked at, on the host's clock. Of several updates a
    /// day the others are counted from it.
    /// </summary>
    public TimeOnly UpdateAt { get; set; }

    /// <summary>Why the ranking cannot be updated by these settings, for the log, or null when it can.</summary>
    public string? Problem() =>
        UpdateEvery >= ShortestInterval && TimeSpan.TicksPerDay % UpdateEvery.Ticks == 0
            ? null
            : $"{Section}:{nameof(UpdateEvery)} must go into a day a whole number of times and be at least {ShortestInterval}, " +
              $"such as 01:00:00 for every hour or 1.00:00:00 for once a day, and is {UpdateEvery}";
}

/// <summary>Refuses settings <see cref="RankingOptions.Problem"/> finds wrong, naming what is wrong.</summary>
public sealed class RankingOptionsValidation : IValidateOptions<RankingOptions>
{
    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, RankingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Problem() is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
    }
}

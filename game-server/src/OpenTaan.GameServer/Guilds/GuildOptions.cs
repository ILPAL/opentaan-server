using Microsoft.Extensions.Options;

namespace OpenTaan.GameServer.Guilds;

/// <summary>Settings bound from the <c>Guilds</c> configuration section.</summary>
/// <remarks>
/// The client's own messages name what founding a guild takes and how long a character that
/// left one must wait, and the shipped settings are what they say. With other settings, the
/// client still shows its own numbers.
/// </remarks>
public sealed class GuildOptions
{
    public const string Section = "Guilds";

    /// <summary>
    /// The most members <see cref="MostMembers"/> may allow. A guild is sent whole in one
    /// packet, which this many members fill to less than half.
    /// </summary>
    public const int MostMembersAllowed = 500;

    /// <summary>The longest name a group may have, in UTF-16 code units.</summary>
    public const int LongestGroupName = 32;

    /// <summary>The level a character needs to found a guild.</summary>
    public ushort MinimumLevel { get; set; }

    /// <summary>The gold founding a guild takes.</summary>
    public uint FoundingCost { get; set; }

    /// <summary>The most members a guild may have, its master included. A guild that has more keeps them.</summary>
    public int MostMembers { get; set; }

    /// <summary>
    /// How long a character that left a guild must wait before it can join one. One that was
    /// expelled need not wait, and one that left may found a guild at once.
    /// </summary>
    public TimeSpan RejoinWait { get; set; }

    /// <summary>What the client lists the members of each grade under.</summary>
    public IReadOnlyDictionary<GuildGrade, string> GroupNames { get; set; } = new Dictionary<GuildGrade, string>();

    /// <summary>Why no guild can be run by these settings, for the log, or null when one can.</summary>
    public string? Problem()
    {
        if (MostMembers is < 1 or > MostMembersAllowed)
        {
            return $"{Section}:{nameof(MostMembers)} must be from 1 to {MostMembersAllowed}, and is {MostMembers}";
        }

        if (RejoinWait < TimeSpan.Zero)
        {
            return $"{Section}:{nameof(RejoinWait)} cannot be negative, and is {RejoinWait}";
        }

        var unnamed = Enum.GetValues<GuildGrade>()
            .Where(grade => !GroupNames.TryGetValue(grade, out var name) || string.IsNullOrWhiteSpace(name) || name.Length > LongestGroupName)
            .ToArray();
        return unnamed.Length > 0
            ? $"{Section}:{nameof(GroupNames)} must give {string.Join(", ", unnamed)} a name of 1 to {LongestGroupName} characters"
            : null;
    }
}

/// <summary>Refuses settings <see cref="GuildOptions.Problem"/> finds wrong, naming what is wrong.</summary>
public sealed class GuildOptionsValidation : IValidateOptions<GuildOptions>
{
    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, GuildOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Problem() is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
    }
}

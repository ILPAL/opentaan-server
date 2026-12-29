namespace OpenTaan.Protocol.Guilds;

/// <summary>A member of a guild who is online, and where.</summary>
/// <param name="CharacterId">The member.</param>
/// <param name="Location">Where it is, which the client shows in brackets after its name.</param>
public sealed record OnlineGuildMember(uint CharacterId, string Location)
{
    /// <summary>Where it is, which the client shows in brackets after its name.</summary>
    public string Location { get; } = Location ?? throw new ArgumentNullException(nameof(Location));
}

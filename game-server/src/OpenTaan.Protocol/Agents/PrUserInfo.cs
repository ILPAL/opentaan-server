using System.Buffers;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Protocol.Agents;

/// <summary>The answer to <see cref="PqUserInfo"/>: the character asked about, or <see cref="NotFound"/>.</summary>
/// <remarks>
/// <para>
/// The client draws the character only when it has both <see cref="Character"/> and
/// <see cref="Appearance"/>; without the character it says there is no such player. Each
/// copy that arrives opens or closes its view of the character, so send one per request
/// and never unasked.
/// </para>
/// <para>
/// The client draws the character's guild from <see cref="CharacterInfo.GuildName"/>. The line
/// of <see cref="TeamName"/> and <see cref="TeamScore"/> is the one in which it shows its own
/// player's team in the league.
/// </para>
/// </remarks>
/// <param name="Character">The character's name, progress and record, or null when there is no such character.</param>
/// <param name="Appearance">How the character looks, or null when there is no such character.</param>
/// <param name="TeamName">The character's team in the league, shown with <see cref="TeamScore"/>; empty hides both.</param>
/// <param name="TeamScore">The team's score, in brackets after its name.</param>
[WireClass("PrUserInfo")]
public sealed record PrUserInfo(CharacterInfo? Character, CharacterAppear? Appearance, string TeamName, uint TeamScore) : IPacket
{
    /// <summary>The answer when there is no such character.</summary>
    public static PrUserInfo NotFound { get; } = new(null, null, string.Empty, 0);

    public static uint RegistryId => WireIdentity<PrUserInfo>.RegistryId;

    /// <summary>The character's team in the league, or empty when it is in none.</summary>
    public string TeamName { get; } = TeamName ?? throw new ArgumentNullException(nameof(TeamName));

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    /// <remarks>Behind each presence flag the client takes an object of any class; this reads only the class it expects there.</remarks>
    public static PacketReadResult<PrUserInfo> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var character = reader.ReadBoolean() ? CharacterInfo.ReadFrom(ref reader) : null;
        var appearance = reader.ReadBoolean() ? CharacterAppear.ReadFrom(ref reader) : null;
        var teamName = reader.ReadUtf16String();
        var teamScore = reader.ReadUInt32();
        return reader.Finish(new PrUserInfo(character, appearance, teamName, teamScore));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteBoolean(Character is not null);
        Character?.WriteTo(writer);
        writer.WriteBoolean(Appearance is not null);
        Appearance?.WriteTo(writer);
        writer.WriteUtf16String(TeamName);
        writer.WriteUInt32(TeamScore);
    }
}

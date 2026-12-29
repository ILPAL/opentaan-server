using System.Buffers;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Protocol.Rankings;

/// <summary>The answer to <see cref="PqRankUserInfo"/>: the character asked about, or <see cref="NotFound"/>.</summary>
/// <remarks>
/// Beside how the character looks, the client shows its level, its
/// <see cref="CharacterInfo.RankScore"/> captioned as experience, its
/// <see cref="CharacterInfo.RankPlacement"/>, its team, its medals and its guild's name.
/// Without <see cref="Appearance"/> it shows an error instead.
/// </remarks>
/// <param name="Character">The character's name, progress and record, or null when there is no such character.</param>
/// <param name="Appearance">How the character looks, or null when there is no such character.</param>
/// <param name="TeamName">The character's team in the league, shown with <see cref="TeamScore"/>; empty leaves that line blank.</param>
/// <param name="TeamScore">The team's score, in brackets after its name.</param>
[WireClass("PrRankUserInfo")]
public sealed record PrRankUserInfo(CharacterInfo? Character, CharacterAppear? Appearance, string TeamName, uint TeamScore) : IPacket
{
    /// <summary>The answer when there is no such character.</summary>
    public static PrRankUserInfo NotFound { get; } = new(null, null, string.Empty, 0);

    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrRankUserInfo>.RegistryId;

    /// <summary>The character's team in the league, or empty when it is in none.</summary>
    public string TeamName { get; } = TeamName ?? throw new ArgumentNullException(nameof(TeamName));

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    /// <remarks>Behind each presence flag the client takes an object of any class; this reads only the class it expects there.</remarks>
    public static PacketReadResult<PrRankUserInfo> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var character = reader.ReadBoolean() ? CharacterInfo.ReadFrom(ref reader) : null;
        var appearance = reader.ReadBoolean() ? CharacterAppear.ReadFrom(ref reader) : null;
        var teamName = reader.ReadUtf16String();
        var teamScore = reader.ReadUInt32();
        return reader.Finish(new PrRankUserInfo(character, appearance, teamName, teamScore));
    }

    /// <summary>Writes the body.</summary>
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

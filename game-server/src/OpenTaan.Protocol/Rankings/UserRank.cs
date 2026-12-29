namespace OpenTaan.Protocol.Rankings;

/// <summary>A character's row in the ranking.</summary>
/// <param name="Place">The character's place, from 1, or <see cref="NotRanked"/>. The client leaves a row without a place out of its list.</param>
/// <param name="Name">The character's name.</param>
/// <param name="PlacesGained">
/// How many places the character has risen, negative when it has fallen. The client shows it as
/// it is, after an arrow up, an arrow down, or for 0 a mark for no change.
/// </param>
/// <param name="CharacterId">The character, which <see cref="PqRankUserInfo"/> sends back when its row is picked.</param>
/// <param name="Experience">The number in the client's last column, which is headed as experience.</param>
/// <param name="Level">The character's level, shown as a badge before its name.</param>
[WireClass("UserRank")]
public sealed record UserRank(int Place, string Name, int PlacesGained, uint CharacterId, uint Experience, uint Level)
{
    /// <summary>The place of a character that is not in the ranking.</summary>
    public const int NotRanked = -1;

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<UserRank>.RegistryId;

    /// <summary>The fewest bytes it can occupy, with an empty name: the id, five 32-bit fields, and the name's count.</summary>
    internal const int MinimumSize = 7 * sizeof(uint);

    /// <summary>The character's name.</summary>
    public string Name { get; init; } = Name ?? throw new ArgumentNullException(nameof(Name));

    internal static UserRank ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var place = reader.ReadInt32();
        var name = reader.ReadUtf16String();
        var placesGained = reader.ReadInt32();
        var characterId = reader.ReadUInt32();
        var experience = reader.ReadUInt32();
        var level = reader.ReadUInt32();
        return new UserRank(place, name, placesGained, characterId, experience, level);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteInt32(Place);
        writer.WriteUtf16String(Name);
        writer.WriteInt32(PlacesGained);
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(Experience);
        writer.WriteUInt32(Level);
    }
}

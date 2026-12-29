namespace OpenTaan.Protocol.Guilds;

/// <summary>A character in a guild, written inline without a registry id.</summary>
/// <param name="CharacterId">The character.</param>
/// <param name="GroupId">The <see cref="GuildGroup"/> it is in.</param>
/// <param name="Name">Its name.</param>
/// <param name="Level">Its level, shown while it is online.</param>
public sealed record GuildMember(uint CharacterId, uint GroupId, string Name, uint Level)
{
    /// <summary>The fewest bytes a member occupies: every field, with an empty name.</summary>
    internal const int MinimumSize = 4 * sizeof(uint);

    /// <summary>Its name.</summary>
    public string Name { get; } = Name ?? throw new ArgumentNullException(nameof(Name));

    internal static GuildMember ReadFrom(ref PacketReader reader)
    {
        var characterId = reader.ReadUInt32();
        var groupId = reader.ReadUInt32();
        var name = reader.ReadUtf16String();
        var level = reader.ReadUInt32();
        return new GuildMember(characterId, groupId, name, level);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(GroupId);
        writer.WriteUtf16String(Name);
        writer.WriteUInt32(Level);
    }
}

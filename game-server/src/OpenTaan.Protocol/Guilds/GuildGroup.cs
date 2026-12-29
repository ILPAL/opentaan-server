namespace OpenTaan.Protocol.Guilds;

/// <summary>
/// One of the groups a guild's members are in, written inline without a registry id. The
/// client lists the members under their group's name, with how many of them are online.
/// </summary>
/// <param name="GroupId">The group, which each <see cref="GuildMember"/> in it names.</param>
/// <param name="Name">The group's name.</param>
/// <param name="Rights">What its members may do.</param>
public sealed record GuildGroup(uint GroupId, string Name, GuildRights Rights)
{
    /// <summary>The fewest bytes a group occupies: every field, with an empty name.</summary>
    internal const int MinimumSize = (2 * sizeof(uint)) + sizeof(byte);

    /// <summary>The group's name.</summary>
    public string Name { get; } = Name ?? throw new ArgumentNullException(nameof(Name));

    internal static GuildGroup ReadFrom(ref PacketReader reader)
    {
        var groupId = reader.ReadUInt32();
        var name = reader.ReadUtf16String();
        var rights = (GuildRights)reader.ReadByte();
        return new GuildGroup(groupId, name, rights);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(GroupId);
        writer.WriteUtf16String(Name);
        writer.WriteByte((byte)Rights);
    }
}

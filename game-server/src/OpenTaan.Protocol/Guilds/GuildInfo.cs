namespace OpenTaan.Protocol.Guilds;

/// <summary>A guild as its members' clients are shown it.</summary>
/// <remarks>
/// The client takes it that each member's group is among <see cref="Groups"/>, and fails on
/// a member of any other. So a guild with such a member cannot be built or read.
/// </remarks>
/// <param name="GuildId">The guild.</param>
/// <param name="Name">Its name.</param>
/// <param name="Notice">The notice its members are shown.</param>
/// <param name="MasterCharacterId">The member who is its master.</param>
/// <param name="Groups">The groups its members are in, in the order the client lists them.</param>
/// <param name="Members">Its members, in the order the client lists them within their group.</param>
[WireClass("GuildInfo")]
public sealed record GuildInfo(
    uint GuildId,
    string Name,
    string Notice,
    uint MasterCharacterId,
    IReadOnlyList<GuildGroup> Groups,
    IReadOnlyList<GuildMember> Members)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<GuildInfo>.RegistryId;

    /// <summary>Its name.</summary>
    public string Name { get; } = Name ?? throw new ArgumentNullException(nameof(Name));

    /// <summary>The notice its members are shown.</summary>
    public string Notice { get; } = Notice ?? throw new ArgumentNullException(nameof(Notice));

    /// <summary>The groups its members are in, in the order the client lists them.</summary>
    public IReadOnlyList<GuildGroup> Groups { get; } = Groups ?? throw new ArgumentNullException(nameof(Groups));

    /// <summary>Its members, in the order the client lists them within their group.</summary>
    public IReadOnlyList<GuildMember> Members { get; } =
        EveryMemberHasItsGroup(Groups, Members ?? throw new ArgumentNullException(nameof(Members)))
            ? Members
            : throw new ArgumentException("Every member must be in one of the guild's groups.", nameof(Members));

    /// <summary>Whether both say the same: every field equal, and both lists equal in order.</summary>
    public bool Equals(GuildInfo? other) =>
        other is not null
        && GuildId == other.GuildId
        && Name == other.Name
        && Notice == other.Notice
        && MasterCharacterId == other.MasterCharacterId
        && Groups.SequenceEqual(other.Groups)
        && Members.SequenceEqual(other.Members);

    /// <summary>A hash of the fields and every entry, consistent with <see cref="Equals(GuildInfo)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(GuildId);
        hash.Add(Name);
        hash.Add(Notice);
        hash.Add(MasterCharacterId);
        foreach (var group in Groups)
        {
            hash.Add(group);
        }

        foreach (var member in Members)
        {
            hash.Add(member);
        }

        return hash.ToHashCode();
    }

    /// <summary>Reads the guild, or returns null once the read has failed.</summary>
    internal static GuildInfo? ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var guildId = reader.ReadUInt32();
        var name = reader.ReadUtf16String();
        var notice = reader.ReadUtf16String();
        var masterCharacterId = reader.ReadUInt32();
        var groups = reader.ReadList(GuildGroup.MinimumSize, GuildGroup.ReadFrom);
        var members = reader.ReadList(GuildMember.MinimumSize, GuildMember.ReadFrom);
        if (!EveryMemberHasItsGroup(groups, members))
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reader.Error == PacketError.None
            ? new GuildInfo(guildId, name, notice, masterCharacterId, groups, members)
            : null;
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(GuildId);
        writer.WriteUtf16String(Name);
        writer.WriteUtf16String(Notice);
        writer.WriteUInt32(MasterCharacterId);
        writer.WriteList(Groups, static (list, group) => group.WriteTo(list));
        writer.WriteList(Members, static (list, member) => member.WriteTo(list));
    }

    private static bool EveryMemberHasItsGroup(IReadOnlyList<GuildGroup> groups, IReadOnlyList<GuildMember> members)
    {
        var groupIds = groups.Select(group => group.GroupId).ToHashSet();
        return members.All(member => groupIds.Contains(member.GroupId));
    }
}

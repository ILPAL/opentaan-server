namespace OpenTaan.Protocol.Friends;

/// <summary>One character's entry for a friend, carried inline in an add reply or the friend list.</summary>
/// <param name="FriendRecordId">The stable identifier of this entry in its owner's list.</param>
/// <param name="CharacterId">The friend's character identifier.</param>
/// <param name="CharacterName">The friend's display name.</param>
/// <param name="GuildName">The guild name carried with each entry. The client reads it and shows it nowhere, so this server sends it empty.</param>
/// <param name="IsOnline">Whether the friend is shown as online. A zero flag on the wire means online.</param>
/// <param name="Status">The relationship's status for the list owner.</param>
/// <param name="GroupId">The group identifier carried with the entry.</param>
/// <param name="Location">The friend's displayed location.</param>
/// <param name="IsBlocked">Whether the list owner blocked the friend.</param>
/// <param name="Level">The friend's current level.</param>
public sealed record FriendInfo(
    uint FriendRecordId,
    uint CharacterId,
    string CharacterName,
    string GuildName,
    bool IsOnline,
    FriendStatus Status,
    uint GroupId,
    string Location,
    bool IsBlocked,
    uint Level)
{
    internal const int MinimumSize = sizeof(uint) * 7 + sizeof(byte) * 3;

    /// <summary>The entry carried by a failed add reply when there is no friend to describe.</summary>
    public static FriendInfo Empty { get; } = new(0, 0, string.Empty, string.Empty, false, FriendStatus.Normal, 0, string.Empty, false, 0);

    internal static FriendInfo ReadFrom(ref PacketReader reader)
    {
        var friendRecordId = reader.ReadUInt32();
        var characterId = reader.ReadUInt32();
        var characterName = reader.ReadUtf16String();
        var guildName = reader.ReadUtf16String();
        var isOnline = !reader.ReadBoolean();
        var status = (FriendStatus)reader.ReadByte();
        var groupId = reader.ReadUInt32();
        var location = reader.ReadUtf16String();
        var isBlocked = reader.ReadBoolean();
        var level = reader.ReadUInt32();
        return new FriendInfo(friendRecordId, characterId, characterName, guildName, isOnline, status, groupId, location, isBlocked, level);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(FriendRecordId);
        writer.WriteUInt32(CharacterId);
        writer.WriteUtf16String(CharacterName);
        writer.WriteUtf16String(GuildName);
        writer.WriteBoolean(!IsOnline);
        writer.WriteByte((byte)Status);
        writer.WriteUInt32(GroupId);
        writer.WriteUtf16String(Location);
        writer.WriteBoolean(IsBlocked);
        writer.WriteUInt32(Level);
    }
}

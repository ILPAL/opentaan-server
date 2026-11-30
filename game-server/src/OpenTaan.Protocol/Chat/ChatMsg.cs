namespace OpenTaan.Protocol.Chat;

/// <summary>A chat line carried inside <see cref="PcChatMsg"/>.</summary>
/// <remarks>
/// A line names its sender twice. <see cref="SenderPlayerId"/> names the player: the client
/// fills in the id its own login was answered with, and shows a room line only when that id is
/// the player id of a slot in its room, so each recipient must be sent the id its room shows
/// for the sender. <see cref="SenderCharacterId"/> names the character speaking: the client
/// fills in its first selected character, and puts the line's bubble or emote over the slot
/// holding that character, in a room and in a lobby that shows its players' characters.
/// </remarks>
[WireClass("ChatMsg")]
public sealed record ChatMsg(
    ChatType Type,
    uint SenderPlayerId,
    uint SenderCharacterId,
    string Reserved,
    string Text,
    string SenderName,
    string WhisperTargetName)
{
    /// <summary>The standard chat editor's limit in UTF-16 code units.</summary>
    public const int MaximumTextLength = 58;

    public static uint RegistryId => WireIdentity<ChatMsg>.RegistryId;

    internal static ChatMsg ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var type = (ChatType)reader.ReadByte();
        var senderPlayerId = reader.ReadUInt32();
        var senderCharacterId = reader.ReadUInt32();
        var reserved = reader.ReadUtf16String();
        var text = reader.ReadUtf16String();
        var senderName = reader.ReadUtf16String();
        var whisperTargetName = reader.ReadUtf16String();
        return new ChatMsg(type, senderPlayerId, senderCharacterId, reserved, text, senderName, whisperTargetName);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Type);
        writer.WriteUInt32(SenderPlayerId);
        writer.WriteUInt32(SenderCharacterId);
        writer.WriteUtf16String(Reserved);
        writer.WriteUtf16String(Text);
        writer.WriteUtf16String(SenderName);
        writer.WriteUtf16String(WhisperTargetName);
    }
}

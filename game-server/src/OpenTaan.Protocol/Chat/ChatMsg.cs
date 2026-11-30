namespace OpenTaan.Protocol.Chat;

/// <summary>A chat line carried inside <see cref="PcChatMsg"/>.</summary>
[WireClass("ChatMsg")]
public sealed record ChatMsg(
    ChatType Type,
    uint SenderCharacterId,
    uint SenderGuildId,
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
        var senderCharacterId = reader.ReadUInt32();
        var senderGuildId = reader.ReadUInt32();
        var reserved = reader.ReadUtf16String();
        var text = reader.ReadUtf16String();
        var senderName = reader.ReadUtf16String();
        var whisperTargetName = reader.ReadUtf16String();
        return new ChatMsg(type, senderCharacterId, senderGuildId, reserved, text, senderName, whisperTargetName);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Type);
        writer.WriteUInt32(SenderCharacterId);
        writer.WriteUInt32(SenderGuildId);
        writer.WriteUtf16String(Reserved);
        writer.WriteUtf16String(Text);
        writer.WriteUtf16String(SenderName);
        writer.WriteUtf16String(WhisperTargetName);
    }
}

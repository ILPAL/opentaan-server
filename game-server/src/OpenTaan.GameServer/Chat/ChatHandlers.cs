using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;

namespace OpenTaan.GameServer.Chat;

/// <summary>Routes general chat from game connections and whispers from bound messenger connections.</summary>
/// <param name="rooms">The sender's room or lobby.</param>
/// <param name="friends">The online characters and their messenger connections.</param>
public sealed class ChatHandlers(RoomDirectory rooms, FriendSystem friends)
{
    internal ValueTask GeneralAsync(ClientSession session, PcChatMsg packet, CancellationToken cancellationToken)
    {
        var message = packet.Message;
        var selected = session.SelectedCharacterNames;
        if (message.Type is ChatType.Lobby or ChatType.Room && CanRelay(message.Text) && selected.Count > 0)
        {
            var (characterId, name) = selected[0];
            var chat = new ChatMsg(message.Type, characterId, 0, string.Empty, message.Text, name, string.Empty);
            rooms.TellChat(session, new PcChatMsg(chat));
        }

        return ValueTask.CompletedTask;
    }

    internal ValueTask WhisperAsync(ClientSession primary, uint characterId, PcChatMsg packet, Action<IPacket> reply)
    {
        var message = packet.Message;
        var selected = primary.SelectedCharacterNames;
        if (message.Type != ChatType.WhisperTo || !CanRelay(message.Text)
            || selected.Count == 0 || selected[0].Id != characterId)
        {
            return ValueTask.CompletedTask;
        }

        var incoming = new ChatMsg(ChatType.WhisperFrom, characterId, 0, string.Empty, message.Text, selected[0].Name, string.Empty);
        var targetName = friends.DeliverWhisper(primary, characterId, message.WhisperTargetName.Trim(), new PcChatMsg(incoming));
        if (targetName is null)
        {
            reply(new PcChatError(ChatError.NoSuchUser));
        }
        else
        {
            reply(new PcChatMsg(incoming with { Type = ChatType.WhisperTo, WhisperTargetName = targetName }));
        }

        return ValueTask.CompletedTask;
    }

    private static bool CanRelay(string text) => text.Length <= ChatMsg.MaximumTextLength && !string.IsNullOrWhiteSpace(text);
}

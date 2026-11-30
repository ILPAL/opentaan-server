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
        if (message.Type is ChatType.Lobby or ChatType.Room or ChatType.Team && CanRelay(message.Text) && selected.Count > 0)
        {
            var (characterId, name) = selected[0];
            var line = new ChatMsg(message.Type, session.PlayerId, characterId, string.Empty, message.Text, name, string.Empty);
            rooms.TellChat(session, characterId, line);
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

        // A whisper is only ever delivered to another player's client: one to a character on
        // the sender's own connection is shown by the echo alone. So only the echo carries
        // the sender's login id.
        var incoming = new ChatMsg(ChatType.WhisperFrom, primary.PublicPlayerId, characterId, string.Empty, message.Text, selected[0].Name, string.Empty);
        var targetName = friends.DeliverWhisper(primary, characterId, message.WhisperTargetName.Trim(), new PcChatMsg(incoming));
        if (targetName is null)
        {
            reply(new PcChatError(ChatError.NoSuchUser));
        }
        else
        {
            reply(new PcChatMsg(incoming with
            {
                Type = ChatType.WhisperTo,
                SenderPlayerId = primary.PlayerId,
                WhisperTargetName = targetName,
            }));
        }

        return ValueTask.CompletedTask;
    }

    private static bool CanRelay(string text) => text.Length <= ChatMsg.MaximumTextLength && !string.IsNullOrWhiteSpace(text);
}

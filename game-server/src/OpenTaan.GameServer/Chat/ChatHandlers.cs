using OpenTaan.GameServer.Friends;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Rooms;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;

namespace OpenTaan.GameServer.Chat;

/// <summary>Routes general chat from game connections, and whispers and guild chat from bound messenger connections.</summary>
/// <param name="rooms">The sender's room or lobby.</param>
/// <param name="friends">The online characters and their messenger connections.</param>
/// <param name="guilds">The guilds shown to those online.</param>
public sealed class ChatHandlers(RoomDirectory rooms, FriendSystem friends, GuildSystem guilds)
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

    internal ValueTask OnMessengerAsync(ClientSession primary, uint characterId, PcChatMsg packet, Action<IPacket> reply)
    {
        var message = packet.Message;
        if (CanRelay(message.Text) && primary.SelectedCharacterNames is [var speaker, ..] && speaker.Id == characterId)
        {
            switch (message.Type)
            {
                case ChatType.WhisperTo:
                    Whisper(primary, speaker, message, reply);
                    break;

                case ChatType.Guild:
                    TellGuild(primary, speaker, message, reply);
                    break;
            }
        }

        return ValueTask.CompletedTask;
    }

    private void Whisper(ClientSession primary, (uint Id, string Name) speaker, ChatMsg message, Action<IPacket> reply)
    {
        // A whisper is only ever delivered to another player's client: one to a character on
        // the sender's own connection is shown by the echo alone. So only the echo carries
        // the sender's login id.
        var incoming = new ChatMsg(ChatType.WhisperFrom, primary.PublicPlayerId, speaker.Id, string.Empty, message.Text, speaker.Name, string.Empty);
        var targetName = friends.DeliverWhisper(primary, speaker.Id, message.WhisperTargetName.Trim(), new PcChatMsg(incoming));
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
    }

    // The client shows its player's line as it sends it, in a guild or not, so the speaker
    // is sent no copy, and is told when the line reached no guild.
    private void TellGuild(ClientSession primary, (uint Id, string Name) speaker, ChatMsg message, Action<IPacket> reply)
    {
        var line = new ChatMsg(ChatType.Guild, primary.PublicPlayerId, speaker.Id, string.Empty, message.Text, speaker.Name, string.Empty);
        if (!guilds.TellOthers(speaker.Id, new PcChatMsg(line)))
        {
            reply(new PcChatError(ChatError.Unknown));
        }
    }

    private static bool CanRelay(string text) => text.Length <= ChatMsg.MaximumTextLength && !string.IsNullOrWhiteSpace(text);
}

using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;

namespace OpenTaan.GameServer.Rooms;

public sealed partial class RoomDirectory
{
    /// <summary>Sends a general chat line to the sender's room or lobby, including the sender.</summary>
    /// <remarks>
    /// A room keeps its members through loading, play and results. Keep the room lock while
    /// checking the lobby as well, so seating a player and sending their chat cannot interleave.
    /// Each recipient is sent the sender's player id as its own client knows it, since a client
    /// drops a room line whose id names no player in its room's slots.
    /// </remarks>
    /// <param name="sender">The connection the line came from.</param>
    /// <param name="characterId">The character speaking: the first one the connection plays.</param>
    /// <param name="line">The line as the sender's own client is sent it.</param>
    internal void TellChat(ClientSession sender, uint characterId, ChatMsg line)
    {
        IPacket LineFor(ClientSession recipient) => new PcChatMsg(line with { SenderPlayerId = sender.PlayerIdFor(recipient) });

        lock (_lock)
        {
            if (sender.IsClosing)
            {
                return;
            }

            if (_roomOf.TryGetValue(sender, out var room))
            {
                if (line.Type == ChatType.Room
                    && room.SlotOf(characterId) is { } slot
                    && room.MemberIn(slot).Session == sender)
                {
                    SendToRoomLocked(room, LineFor);
                }
            }
            else if (line.Type == ChatType.Lobby)
            {
                lobbies.TellChat(sender, characterId, LineFor);
            }
        }
    }
}

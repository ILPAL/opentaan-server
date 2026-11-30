using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Chat;

namespace OpenTaan.GameServer.Rooms;

public sealed partial class RoomDirectory
{
    /// <summary>Sends a general chat line to the sender's room or lobby, including the sender.</summary>
    /// <remarks>
    /// A room keeps its members through loading, play and results. Keep the room lock while
    /// checking the lobby as well, so seating a player and sending their chat cannot interleave.
    /// </remarks>
    internal void TellChat(ClientSession sender, PcChatMsg packet)
    {
        lock (_lock)
        {
            if (sender.IsClosing)
            {
                return;
            }

            if (_roomOf.TryGetValue(sender, out var room))
            {
                if (packet.Message.Type == ChatType.Room
                    && room.SlotOf(packet.Message.SenderCharacterId) is { } slot
                    && room.MemberIn(slot).Session == sender)
                {
                    SendToRoomLocked(room, packet);
                }
            }
            else if (packet.Message.Type == ChatType.Lobby)
            {
                lobbies.TellChat(sender, packet);
            }
        }
    }
}

using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Chat;

namespace OpenTaan.GameServer.Rooms;

public sealed partial class RoomDirectory
{
    /// <summary>Sends a general chat line to the sender's lobby, room or team, including the sender.</summary>
    /// <remarks>
    /// A room keeps its members through loading, play and results. Keep the room lock while
    /// checking the lobby as well, so seating a player and sending their chat cannot interleave.
    /// Each recipient is sent the sender's player id as its own client knows it, since a client
    /// drops a room line whose id names no player in its room's slots.
    /// A team line goes to the members with a character on the speaking character's team, while
    /// the room has its match. The client offers team chat only during the match itself, but a
    /// line typed just before the match ends arrives after it, so the result screen still takes one.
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
                if (room.SlotOf(characterId) is not { } slot || room.MemberIn(slot).Session != sender)
                {
                    return;
                }

                if (line.Type == ChatType.Room)
                {
                    SendToRoomLocked(room, LineFor);
                }
                else if (line.Type == ChatType.Team && room.Match is not null)
                {
                    foreach (var member in room.MembersOn(Seating.TeamOf(slot)))
                    {
                        member.Session.Send(LineFor(member.Session));
                    }
                }
            }
            else if (line.Type == ChatType.Lobby)
            {
                lobbies.TellChat(sender, characterId, LineFor);
            }
        }
    }
}

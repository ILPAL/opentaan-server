using OpenTaan.GameServer;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    // With a messenger, a login id is private and differs from the public id every other
    // player sees, so each copy of a line must carry the id its own recipient knows.
    [Fact]
    public async Task ChatNamesItsSenderByThePlayerIdEachRecipientIsShown()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var host = await server.ConnectAsync();
        await using var guest = await server.ConnectAsync();
        var hostLogin = await EnterMessengerLobbyAsync(host, "Linh");
        var guestLogin = await EnterMessengerLobbyAsync(guest, "Hanh");
        await host.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        await using var hostMessenger = await BindMessengerAndReadMailAsync(server, host, hostLogin);
        await using var guestMessenger = await BindMessengerAndReadMailAsync(server, guest, guestLogin);

        await host.SendAsync(Line(ChatType.Lobby, hostLogin.PlayerId, "Linh", "Ai vào phòng không?"));
        Assert.Equal(hostLogin.PlayerId, await SenderIdAsync(host));
        var hostToldInLobby = await SenderIdAsync(guest);
        Assert.NotEqual(hostLogin.PlayerId, hostToldInLobby);

        await host.SendAsync(new PqGameSessionCreate(Playing.Requested(), Playing.Report));
        await guest.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        await guest.ReceiveAsync(PcLobbyUpdateRoomList.TryRead);
        var hostInit = await host.ReceiveAsync(PcGameSessionInit.TryRead);
        await guest.SendAsync(new PqGameSessionEnter(hostInit.Room.RoomNumber, string.Empty, Playing.Report));
        var guestInit = await guest.ReceiveAsync(PcGameSessionInit.TryRead);
        var guestSlot = (await host.ReceiveAsync(PcGameSessionUpdateSlot.TryRead)).Slot;

        var hostShownToGuest = guestInit.Slots[0].Occupant!.PlayerId;
        Assert.Equal(hostShownToGuest, hostToldInLobby);

        await host.SendAsync(Line(ChatType.Room, hostLogin.PlayerId, "Linh", "Sẵn sàng chưa?"));
        await SpeakerShownAsync(host, hostInit.Slots[0]);
        await SpeakerShownAsync(guest, guestInit.Slots[0]);

        await guest.SendAsync(Line(ChatType.Room, guestLogin.PlayerId, "Hanh", "Rồi!"));
        await SpeakerShownAsync(guest, guestInit.Slots[guestSlot.SlotIndex]);
        await SpeakerShownAsync(host, guestSlot);

        await hostMessenger.SendAsync(new PcChatMsg(new ChatMsg(
            ChatType.WhisperTo, hostLogin.PlayerId, 0, string.Empty, "Bí mật nhé", "Linh", "Hanh")));
        Assert.Equal(hostShownToGuest, await SenderIdAsync(guestMessenger));
        Assert.Equal(hostLogin.PlayerId, await SenderIdAsync(hostMessenger));
    }

    private static PcChatMsg Line(ChatType type, uint senderPlayerId, string senderName, string text) =>
        new(new ChatMsg(type, senderPlayerId, 0, string.Empty, text, senderName, string.Empty));

    private static async Task<uint> SenderIdAsync(LoopbackClient client) =>
        (await client.ReceiveAsync(PcChatMsg.TryRead)).Message.SenderPlayerId;

    // The client shows a room line only from a player in its slots, and puts its bubble over
    // the slot of the character the line names.
    private static async Task SpeakerShownAsync(LoopbackClient client, GameSlotInfo slot)
    {
        var line = (await client.ReceiveAsync(PcChatMsg.TryRead)).Message;
        Assert.Equal((slot.Occupant!.PlayerId, slot.Occupant.CharacterId), (line.SenderPlayerId, line.SenderCharacterId));
    }
}

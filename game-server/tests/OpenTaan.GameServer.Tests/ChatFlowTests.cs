using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Lobby;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

public sealed class ChatFlowTests
{
    [Fact]
    public async Task LobbyChatUsesTheFirstSelectedCharacterAndStaysInTheChannelLobby()
    {
        var services = Services();
        await using var sender = await ArriveAsync(services, ChannelId, "Linh", "Minh");
        await using var listener = await ArriveAsync(services, ChannelId, "Hanh");
        await using var otherChannel = await ArriveAsync(services, OtherChannelId, "Phong");
        await using var inRoom = await ArriveAsync(services, ChannelId, "Quang");
        await CreatedAsync(inRoom);
        await EnterLobbyAsync(sender);
        await EnterLobbyAsync(listener, sender);
        await EnterLobbyAsync(otherChannel);

        var message = new string('à', ChatMsg.MaximumTextLength - 2) + "😀";
        var submitted = new ChatMsg(ChatType.Lobby, listener.CharacterIds[0], uint.MaxValue, "GM", message, "Hanh", "Phong");
        await sender.SendAsync(new PcChatMsg(submitted with { Type = ChatType.Room }));
        await sender.SendAsync(new PcChatMsg(submitted with { Text = message + "!" }));
        await sender.SendAsync(new PcChatMsg(submitted));

        var expected = new PcChatMsg(new ChatMsg(
            ChatType.Lobby, sender.CharacterIds[0], 0, string.Empty, message, "Linh", string.Empty));
        await EveryoneToldAsync(expected, PcChatMsg.TryRead, sender, listener);
        await QuietAsync(sender, listener, otherChannel, inRoom);
    }

    [Fact]
    public async Task RoomChatStaysWithRoomMembersWhileWaitingPlayingAndViewingResults()
    {
        var services = Services();
        await using var host = await ArriveAsync(services, ChannelId, "Linh");
        await using var guest = await ArriveAsync(services, ChannelId, "Hanh");
        await using var otherRoom = await ArriveAsync(services, ChannelId, "Phong");
        await using var inLobby = await ArriveAsync(services, ChannelId, "Quang");
        await CreatedAsync(otherRoom);
        await EnterLobbyAsync(host);
        await MissionRoomAsync(host, guest);

        // The stock client leaves the lobby after the server sends the room.
        await host.SendAsync(new PqLobbyLeave());
        await host.ReceiveAsync(PrLobbyLeave.TryRead);
        await EnterLobbyAsync(inLobby);

        await host.SendAsync(new PcChatMsg(new ChatMsg(
            ChatType.Lobby, host.CharacterIds[0], 0, string.Empty, "Cả đội sẵn sàng?", "Linh", string.Empty)));
        await SendRoomChatAsync("Cả đội sẵn sàng?", host, guest);
        await QuietAsync(host, guest, otherRoom, inLobby);

        await StartedAsync(host, host, guest);
        await inLobby.ReceiveAsync(PcLobbyUpdateRoomList.TryRead);
        await LevelBegunAsync(1, host, guest);
        await SendRoomChatAsync("Bắt đầu!", host, guest);
        await QuietAsync(host, guest, otherRoom, inLobby);

        await GiveUpAndEndAsync(host, guest);
        await SendRoomChatAsync("Chơi lại nhé?", host, guest);
        await QuietAsync(host, guest, otherRoom, inLobby);
    }

    private static async Task SendRoomChatAsync(string text, Player host, Player guest)
    {
        var packet = new PcChatMsg(new ChatMsg(
            ChatType.Room, host.CharacterIds[0], 0, string.Empty, text, host.Characters[0].Name, string.Empty));
        await host.SendAsync(packet);
        await EveryoneToldAsync(packet, PcChatMsg.TryRead, host, guest);
    }
}

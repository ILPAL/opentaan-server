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
        var submitted = new ChatMsg(ChatType.Lobby, listener.PlayerId, uint.MaxValue, "GM", message, "Hanh", "Phong");
        await sender.SendAsync(new PcChatMsg(submitted with { Type = ChatType.Room }));
        await sender.SendAsync(new PcChatMsg(submitted with { Text = message + "!" }));
        await sender.SendAsync(new PcChatMsg(submitted));

        var expected = new PcChatMsg(new ChatMsg(
            ChatType.Lobby, sender.PlayerId, sender.CharacterIds[0], string.Empty, message, "Linh", string.Empty));
        await EveryoneToldAsync(expected, PcChatMsg.TryRead, sender, listener);
        await QuietAsync(sender, listener, otherChannel, inRoom);
    }

    // The client puts a room line's bubble over the slot holding the character the line
    // names, so a player with two characters must be named by the one that speaks.
    [Fact]
    public async Task RoomChatNamesTheSpeakingCharacterSoItsBubbleShowsOverThatCharacter()
    {
        var services = Services();
        await using var host = await ArriveAsync(services, ChannelId, "Linh", "Minh");
        await using var guest = await ArriveAsync(services, ChannelId, "Hanh");
        var roomNumber = (await CreatedAsync(host)).Room.RoomNumber;
        var slots = (await SeatedAsync(guest, roomNumber, host)).Slots;

        await host.SendAsync(new PcChatMsg(new ChatMsg(
            ChatType.Room, host.PlayerId, host.CharacterIds[1], string.Empty, "Hai người một nhà", "Minh", string.Empty)));

        var expected = new PcChatMsg(new ChatMsg(
            ChatType.Room, host.PlayerId, host.CharacterIds[0], string.Empty, "Hai người một nhà", "Linh", string.Empty));
        await EveryoneToldAsync(expected, PcChatMsg.TryRead, host, guest);
        var speaking = Assert.Single(slots, slot => slot.Occupant?.CharacterId == expected.Message.SenderCharacterId);
        Assert.Equal(expected.Message.SenderName, speaking.Occupant!.Name);
        await QuietAsync(host, guest);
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
            ChatType.Lobby, host.PlayerId, 0, string.Empty, "Cả đội sẵn sàng?", "Linh", string.Empty)));
        await SpeakAsync(ChatType.Room, "Cả đội sẵn sàng?", host, host, guest);
        await QuietAsync(host, guest, otherRoom, inLobby);

        await StartedAsync(host, host, guest);
        await inLobby.ReceiveAsync(PcLobbyUpdateRoomList.TryRead);
        await LevelBegunAsync(1, host, guest);
        await SpeakAsync(ChatType.Room, "Bắt đầu!", host, host, guest);
        await QuietAsync(host, guest, otherRoom, inLobby);

        await GiveUpAndEndAsync(host, guest);
        await SpeakAsync(ChatType.Room, "Chơi lại nhé?", host, host, guest);
        await QuietAsync(host, guest, otherRoom, inLobby);
    }

    [Fact]
    public async Task TeamChatReachesOnlyTheSpeakersTeamOnceTheMatchStarts()
    {
        var services = Services(time: new ManualTime());
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var second = await ArriveAsync(services, ChannelId, "Rồng");
        await using var third = await ArriveAsync(services, ChannelId, "Linh");
        await using var fourth = await ArriveAsync(services, ChannelId, "Hoang");
        Player[] everyone = [host, second, third, fourth];
        await TeamRoomAsync(host, second, third, fourth);

        // The client offers team chat only in a match.
        await host.SendAsync(Line(ChatType.Team, host, "Chưa bắt đầu mà"));
        await QuietAsync(everyone);

        await StartedAsync(host, everyone);
        await SpeakAsync(ChatType.Team, "Bắn bên trái", host, host, third);
        await SpeakAsync(ChatType.Team, "Nấp sau đá", second, second, fourth);
        await QuietAsync(everyone);
    }

    [Fact]
    public async Task TeamChatInAMissionReachesEveryPlayerThroughTheResultScreen()
    {
        var services = Services();
        await using var host = await ArriveAsync(services, ChannelId, "Linh");
        await using var guest = await ArriveAsync(services, ChannelId, "Hanh");
        await MissionRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await LevelBegunAsync(1, host, guest);

        await SpeakAsync(ChatType.Team, "Cùng lên!", guest, host, guest);
        await QuietAsync(host, guest);

        // A line typed just before the match ends can arrive after it.
        await GiveUpAndEndAsync(host, guest);
        await SpeakAsync(ChatType.Team, "Suýt nữa thì thắng", host, host, guest);
        await QuietAsync(host, guest);
    }

    // The speaker sends a line, and each of those told reads it, the speaker's own client
    // included: it does not show its own line until the server sends it back.
    private static async Task SpeakAsync(ChatType type, string text, Player speaker, params Player[] told)
    {
        await speaker.SendAsync(Line(type, speaker, text));
        await EveryoneToldAsync(Line(type, speaker, text), PcChatMsg.TryRead, told);
    }

    private static PcChatMsg Line(ChatType type, Player speaker, string text) => new(new ChatMsg(
        type, speaker.PlayerId, speaker.CharacterIds[0], string.Empty, text, speaker.Characters[0].Name, string.Empty));
}

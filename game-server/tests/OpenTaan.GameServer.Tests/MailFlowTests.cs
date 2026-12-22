using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Mail;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    private static CancellationToken MailTestCancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MailWaitsForAgentLoginAndUsesTheRecipientsAccountSlot()
    {
        var characters = new InMemoryCharacterStore();
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false,
            characterStore: characters);
        await using var sender = await server.ConnectAsync();
        var senderLogin = await EnterMessengerLobbyAsync(sender, "Linh", channelId: 3);
        await using var reader = await server.ConnectAsync();
        var readerLogin = await EnterMessengerLobbyAsync(reader, "Hanh", channelId: 2, secondaryName: "Nhung");
        var readerSecondary = characters.FindByName("Nhung")!;

        Assert.True(await server.Services.Mail.DeliverGoldAsync(senderLogin.CharacterId, "Postage", "", 500, null, MailTestCancellation));
        await CheckGameConnectionQuietAsync(sender);
        await using var senderAgent = await BindMessengerAsync(server, senderLogin);
        var grant = Assert.Single((await sender.ReceiveAsync(PcUpdateMail.TryRead)).Letters);
        await sender.SendAsync(new PqAcceptMail(0, grant.MailId, grant.Attachments));
        Assert.Equal(AcceptMailResult.Accepted, (await sender.ReceiveAsync(PrAcceptMail.TryRead)).Result);
        Assert.Equal(PcUpdateMoney.GoldOf(0, characters.FindById(senderLogin.CharacterId)!.Info.Gold),
            await sender.ReceiveAsync(PcUpdateMoney.TryRead));
        Assert.Equal(0u, (await sender.ReceiveAsync(PcUpdateMail.TryRead)).Unread);

        await sender.SendAsync(new PqSendMail(0, "NHUNG", "Chào", "Đọc sau", MailKind.Normal));
        Assert.Equal(new PrSendMail(0, SendMailResult.Sent), await sender.ReceiveAsync(PrSendMail.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(0, characters.FindById(senderLogin.CharacterId)!.Info.Gold),
            await sender.ReceiveAsync(PcUpdateMoney.TryRead));
        await CheckGameConnectionQuietAsync(reader);

        await using var readerAgent = await BindMessengerAsync(server, readerLogin);
        var primary = await reader.ReceiveAsync(PcUpdateMail.TryRead);
        Assert.Equal(0, primary.Slot);
        Assert.Empty(primary.Letters);
        var secondary = await reader.ReceiveAsync(PcUpdateMail.TryRead);
        Assert.Equal((1, 1u, 1u), ((int)secondary.Slot, secondary.Total, secondary.Unread));
        var letter = Assert.Single(secondary.Letters);
        Assert.Equal(("Linh", "Chào", "Đọc sau"), (letter.Sender, letter.Title, letter.Body));

        await reader.SendAsync(new PqSetMailState(0, letter.MailId, MailState.Read));
        Assert.False((await reader.ReceiveAsync(PrSetMailState.TryRead)).Changed);
        await reader.SendAsync(new PqSetMailState(1, letter.MailId, MailState.Read));
        Assert.Equal(new PrSetMailState(1, letter.MailId, MailState.Read, true), await reader.ReceiveAsync(PrSetMailState.TryRead));
        Assert.Equal(MailState.Read, Assert.Single(await characters.ReadMailboxAsync(readerSecondary.CharacterId, MailTestCancellation)).State);

        Assert.True(await server.Services.Mail.DeliverGoldAsync(readerSecondary.CharacterId, "Gold", "", 125, null, MailTestCancellation));
        var live = await reader.ReceiveAsync(PcUpdateMail.TryRead);
        var gold = Assert.Single(live.Letters, item => item.Kind == MailKind.System);
        var echoed = Assert.IsType<MailAttachGold>(Assert.Single(gold.Attachments)) with { Amount = uint.MaxValue };
        await reader.SendAsync(new PqAcceptMail(1, gold.MailId, [echoed]));
        Assert.Equal(new PrAcceptMail(1, AcceptMailResult.Accepted, gold.MailId), await reader.ReceiveAsync(PrAcceptMail.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(1, readerSecondary.Info.Gold + 125), await reader.ReceiveAsync(PcUpdateMoney.TryRead));
        Assert.Equal(0u, (await reader.ReceiveAsync(PcUpdateMail.TryRead)).Unread);
        await reader.SendAsync(new PqAcceptMail(1, gold.MailId, [echoed]));
        Assert.Equal(AcceptMailResult.Failed, (await reader.ReceiveAsync(PrAcceptMail.TryRead)).Result);

        await reader.SendAsync(new PqSendMail(1, "Linh", "Reply", "", MailKind.Normal));
        Assert.Equal(new PrSendMail(1, SendMailResult.Sent), await reader.ReceiveAsync(PrSendMail.TryRead));
        Assert.Equal(PcUpdateMoney.GoldOf(1, readerSecondary.Info.Gold + 25), await reader.ReceiveAsync(PcUpdateMoney.TryRead));
        var reply = Assert.Single((await sender.ReceiveAsync(PcUpdateMail.TryRead)).Letters, item => item.Sender == "Nhung");
        await sender.SendAsync(new PqSetMailState(0, reply.MailId, MailState.Deleted));
        Assert.True((await sender.ReceiveAsync(PrSetMailState.TryRead)).Changed);
        var afterDeletion = await sender.ReceiveAsync(PcUpdateMail.TryRead);
        Assert.Equal(0u, afterDeletion.Unread);
        Assert.DoesNotContain(afterDeletion.Letters, item => item.MailId == reply.MailId);
    }

    [Fact]
    public async Task ARenamedCharacterIsStillSentItsMailboxWhenALetterComes()
    {
        var characters = new InMemoryCharacterStore();
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false,
            characterStore: characters);
        await using var reader = await server.ConnectAsync();
        var readerLogin = await EnterMessengerLobbyAsync(reader, "Hanh", channelId: 2);
        await using var readerAgent = await BindMessengerAsync(server, readerLogin);
        Assert.Empty((await reader.ReceiveAsync(PcUpdateMail.TryRead)).Letters);
        var card = Assert.Single((await characters.GrantAsync(
            readerLogin.CharacterId, [new(SessionHarness.RenameItemId, 1, null, null, 0, 0, 0)], DateTimeOffset.UtcNow, MailTestCancellation)).Items);
        await reader.SendAsync(new PqUseInventoryItem(
            0, card.ItemUid, SessionHarness.RenameItemId, InventoryTypeIds.Of(0, InventoryKind.Items), "Nhung"));
        await reader.ReceiveAsync(PcUpdateInventory.TryRead);
        await reader.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        await reader.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        Assert.Equal(UseItemResult.Used, (await reader.ReceiveAsync(PrUseInventoryItem.TryRead)).Result);

        Assert.True(await server.Services.Mail.DeliverGoldAsync(readerLogin.CharacterId, "Gold", "", 125, null, MailTestCancellation));

        var live = await reader.ReceiveAsync(PcUpdateMail.TryRead);
        Assert.Equal((0, 1u), ((int)live.Slot, live.Unread));
        await CheckGameConnectionQuietAsync(reader);
    }

    [Fact]
    public async Task ReenteringTheLobbyWithAnAttachedAgentRefreshesBothInboxes()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var game = await server.ConnectAsync();
        var login = await EnterMessengerLobbyAsync(game, "Linh", secondaryName: "Hanh");
        await using var messenger = await BindMessengerAsync(server, login);
        Assert.Equal(0, (await game.ReceiveAsync(PcUpdateMail.TryRead)).Slot);
        Assert.Equal(1, (await game.ReceiveAsync(PcUpdateMail.TryRead)).Slot);

        await game.SendAsync(new PqLobbyEnter(0, 0xFF, 0xFFFFFFFF));
        await game.ReceiveAsync(PrLobbyEnter.TryRead);
        await game.ReceiveAsync(PcLobbyInitRoomList.TryRead);
        await game.ReceiveAsync(PcLobbyInitUserList.TryRead);
        await game.ReceiveAsync(PcGameAgentList.TryRead);
        await game.ReceiveAsync(PcFriendFirst.TryRead);
        await game.ReceiveAsync(PcFriendList.TryRead);
        Assert.Equal(0, (await game.ReceiveAsync(PcUpdateMail.TryRead)).Slot);
        Assert.Equal(1, (await game.ReceiveAsync(PcUpdateMail.TryRead)).Slot);
    }
}

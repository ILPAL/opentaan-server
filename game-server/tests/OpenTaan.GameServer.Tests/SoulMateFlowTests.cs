using OpenTaan.GameServer;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.SoulMates;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    [Fact]
    public async Task SoulMatesCanInviteAcceptReconnectRemoveAndDecline()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var first = await server.ConnectAsync();
        await using var second = await server.ConnectAsync();
        var firstLogin = await EnterMessengerLobbyAsync(first, "Alice");
        var secondLogin = await EnterMessengerLobbyAsync(second, "Bobby");
        await first.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        await using var requester = await AttachSoulMateMessengerAsync(server, firstLogin);
        await using var target = await AttachSoulMateMessengerAsync(server, secondLogin);

        await requester.SendAsync(new PqSoulMateAddSoulMate("Nobody"));
        Assert.Equal(new PrSoulMateAddSoulMate(1, "Nobody"), await requester.ReceiveAsync(PrSoulMateAddSoulMate.TryRead));
        await requester.SendAsync(new PqSoulMateAddSoulMate("bOBBY"));
        Assert.Equal(new PrSoulMateAddSoulMate(0, "Bobby"), await requester.ReceiveAsync(PrSoulMateAddSoulMate.TryRead));
        Assert.Equal(new PcSoulMateRequestedAddSoulMate(firstLogin.CharacterId, "Alice"),
            await second.ReceiveAsync(PcSoulMateRequestedAddSoulMate.TryRead));

        await target.SendAsync(new PrSoulMateRequestedAddSoulMate("Alice", firstLogin.CharacterId, true));
        Assert.Equal(secondLogin.CharacterId, await ReadMateAsync(first));
        Assert.Equal(new PcSoulMateResultAddSoulMate("Bobby", 0), await first.ReceiveAsync(PcSoulMateResultAddSoulMate.TryRead));
        Assert.Equal(firstLogin.CharacterId, await ReadMateAsync(target));
        Assert.Equal(new PcSoulMateResultAddSoulMate("Alice", 0), await target.ReceiveAsync(PcSoulMateResultAddSoulMate.TryRead));

        await target.SendAsync(new PrSoulMateRequestedAddSoulMate("Alice", firstLogin.CharacterId, true));
        await target.SendAsync(new PqSoulMateAddSoulMate("Bobby"));
        Assert.Equal(new PrSoulMateAddSoulMate(2, "Bobby"), await target.ReceiveAsync(PrSoulMateAddSoulMate.TryRead));

        var bonus = PcSoulMateUpdateBonusSetting.ForSlot(1, true, false);
        await second.SendAsync(bonus with { TargetCharacterId = firstLogin.CharacterId });
        Assert.Equal(bonus, await second.ReceiveAsync(PcSoulMateUpdateBonusSetting.TryRead));

        await second.DisposeAsync();
        Assert.True(await target.IsClosedByServerAsync());
        await first.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        Assert.Equal(new PcSoulMateTellLogInOut(secondLogin.CharacterId, string.Empty, string.Empty, false),
            await first.ReceiveAsync(PcSoulMateTellLogInOut.TryRead));

        await using var returningGame = await server.ConnectAsync();
        var returningLogin = await EnterMessengerLobbyAsync(returningGame, "Bobby", createCharacter: false);
        Assert.Equal(secondLogin.CharacterId, returningLogin.CharacterId);
        Assert.Equal(firstLogin.CharacterId, await ReadMateAsync(returningGame));
        Assert.Equal(bonus, await returningGame.ReceiveAsync(PcSoulMateUpdateBonusSetting.TryRead));
        await first.ReceiveAsync(PcLobbyUpdateUserList.TryRead);
        Assert.Equal(new PcSoulMateTellLogInOut(secondLogin.CharacterId, "Lobby", string.Empty, true),
            await first.ReceiveAsync(PcSoulMateTellLogInOut.TryRead));

        await using var returningAgent = await AttachSoulMateMessengerAsync(server, returningLogin);
        await returningAgent.SendAsync(new PqSoulMateDelSoulMate(firstLogin.CharacterId));
        var removed = new PcSoulMateDelSoulMate(secondLogin.CharacterId, firstLogin.CharacterId, 0);
        Assert.Equal(removed, await returningAgent.ReceiveAsync(PcSoulMateDelSoulMate.TryRead));
        Assert.Equal(removed, await first.ReceiveAsync(PcSoulMateDelSoulMate.TryRead));

        await requester.SendAsync(new PqSoulMateAddSoulMate("Bobby"));
        Assert.Equal(0, (await requester.ReceiveAsync(PrSoulMateAddSoulMate.TryRead)).ResultCode);
        await returningGame.ReceiveAsync(PcSoulMateRequestedAddSoulMate.TryRead);
        await returningAgent.SendAsync(new PrSoulMateRequestedAddSoulMate("Alice", firstLogin.CharacterId, false));
        Assert.Equal(new PcSoulMateResultAddSoulMate("Bobby", 1), await first.ReceiveAsync(PcSoulMateResultAddSoulMate.TryRead));
    }

    private static async Task<LoopbackClient> AttachSoulMateMessengerAsync(RunningServer server, PqLoginAgent login)
    {
        var agent = await server.ConnectMessengerAsync();
        await agent.SendAsync(login);
        Assert.Equal(0, (await agent.ReceiveAsync(PrLoginAgent.TryRead)).StatusCode);
        return agent;
    }

    private static async Task<uint> ReadMateAsync(LoopbackClient client)
    {
        var packet = await client.ReceiveAsync(PcSoulMateAddSoulMate.TryRead);
        var mate = Assert.Single(packet.MateInfos);
        Assert.Equal(mate.MateId, Assert.Single(packet.Appearances).Field08);
        Assert.Equal(mate.MateId, Assert.Single(packet.OnlineMateIds));
        Assert.Equal("Lobby", Assert.Single(packet.OnlineStatusTexts));
        return mate.MateId;
    }
}

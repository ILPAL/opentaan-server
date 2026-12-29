using System.Buffers.Binary;
using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// The Super room a necklace makes of its wearer's room, through real sessions on loopback
/// sockets: who is told of it, when it changes, and what a match in it pays. Every value is
/// invented.
/// </summary>
public sealed class SuperRoomFlowTests
{
    private static readonly ItemPlace Neck = new(InventoryKind.Equipment, 12);

    private readonly InMemoryCharacterStore _characters = new(new InMemoryAccountStore(0));
    private readonly ManualTime _time = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AWearersRoomIsShownAsASuperRoomToItsHostTheLobbyAndWhoeverEnters()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi", "Linh");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await using var watcher = await ArriveAsync(services, ChannelId, "Hoang");
        await EnterLobbyAsync(watcher);

        // Either character of the host's connection makes it one.
        await WearNecklaceAsync(host, position: 1);

        var created = await CreatedAsync(host);
        Assert.Equal(GameSessionInfo.SuperGrade, created.Room.Grade);
        Assert.Equal(GameSessionInfo.SuperGrade, await ListedGradeAsync(watcher));
        Assert.Equal(GameSessionInfo.SuperGrade, (await SeatedAsync(guest, created.Room.RoomNumber, host)).Room.Grade);
        Assert.Equal(GameSessionInfo.SuperGrade, await ListedGradeAsync(watcher));
        await QuietAsync(host, guest, watcher);
    }

    [Theory]
    [InlineData(AbilityTypes.Necklace, 30)]
    [InlineData(AbilityTypes.SuperRoom, 0)]
    public async Task ANecklaceWithoutTheAbilityOrOneThatExpiredMakesNoSuperRoom(byte ability, int daysLeft)
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await WearNecklaceAsync(host, ability: ability);
        _time.Advance(TimeSpan.FromDays(30 - daysLeft));

        Assert.Equal(0, (await CreatedAsync(host)).Room.Grade);
        await QuietAsync(host);
    }

    [Fact]
    public async Task OnlyTheHostsNecklaceCounts()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await WearNecklaceAsync(guest);

        var created = await CreatedAsync(host);
        Assert.Equal(0, created.Room.Grade);
        Assert.Equal(0, (await SeatedAsync(guest, created.Room.RoomNumber, host)).Room.Grade);
        await QuietAsync(host, guest);

        // Once the wearer hosts it, the room is one.
        Assert.Equal(LeaveResult.Left, await LeaveAsync(host));
        await HandedOverAsync(guest);
        await GradeToldAsync(GameSessionInfo.SuperGrade, guest);
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task AHostTakingTheNecklaceOffOrPuttingItOnChangesTheRoomForEveryoneAndTheLobby()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await using var watcher = await ArriveAsync(services, ChannelId, "Hoang");
        var necklace = await WearNecklaceAsync(host);
        var number = (await CreatedAsync(host)).Room.RoomNumber;
        await SeatedAsync(guest, number, host);
        await EnterLobbyAsync(watcher);
        var bag = new ItemPlace(InventoryKind.Items, 0);

        foreach (var (from, to, grade) in new[] { (Neck, bag, (byte)0), (bag, Neck, GameSessionInfo.SuperGrade) })
        {
            await MoveAsync(host, necklace, from, to);

            await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
            await host.ReceiveAsync<PcUpdateInventory>(PcUpdateInventory.TryRead);
            foreach (var player in new[] { host, guest })
            {
                await player.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead);
            }

            await GradeToldAsync(grade, host, guest);
            Assert.Equal(grade, await ListedGradeAsync(watcher));
            await host.ReceiveAsync<PrMoveInventoryItem>(PrMoveInventoryItem.TryRead);
        }

        await QuietAsync(host, guest, watcher);
    }

    [Fact]
    public async Task ARoomHandedToAPlayerWithoutTheNecklaceIsNoLongerOne()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await using var watcher = await ArriveAsync(services, ChannelId, "Hoang");
        await WearNecklaceAsync(host);
        await SeatedAsync(guest, (await CreatedAsync(host)).Room.RoomNumber, host);
        await EnterLobbyAsync(watcher);

        Assert.Equal(LeaveResult.Left, await LeaveAsync(host));

        await HandedOverAsync(guest);
        await GradeToldAsync(0, guest);
        Assert.Equal(0, await ListedGradeAsync(watcher));
        await QuietAsync(host, guest, watcher);
    }

    [Fact]
    public async Task AMatchInASuperRoomPaysEachWhoFinishesATenthMoreAndOneWhoGaveUpNothing()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await WearNecklaceAsync(host);
        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);

        await guest.SendAsync(new PcGamePlayGiveUp());

        // A tenth of the 60 experience and 180 gold of a win.
        var result = await ResultAsync(host, guest);
        Assert.Equal([new ResultBonus(ResultBonus.AccessoryType, 6, 18)], result.Slots[0].Bonuses);
        Assert.Equal((66u, 198u), (result.Slots[0].ExpReward, result.Slots[0].GoldReward));
        Assert.Empty(result.Slots[2].Bonuses);
        Assert.Equal((0u, 0u), (result.Slots[2].ExpReward, result.Slots[2].GoldReward));
        Assert.Equal((66u, 198u), await PaidAsync(host));
        Assert.Equal((0u, 0u), await PaidAsync(guest));
    }

    [Fact]
    public async Task AMissionInASuperRoomPaysEveryoneWhoPlayedItATenthMoreRoundedDown()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await WearNecklaceAsync(host);
        await MissionRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await LevelBegunAsync(1, host, guest);
        await FirstTurnAsync(1, 0, host, guest);
        await ShotAsync(host, 0, guest);
        var (x, y, _) = MatchRules.CommonStart;
        foreach (var (player, slot, direction) in new[] { (host, (byte)0, (byte)1), (guest, (byte)1, (byte)0) })
        {
            await player.SendAsync(new PqGamePlayMakeGhost(slot));
            await EveryoneToldAsync(new PcGamePlayMakeGhost(slot, x, y, direction), PcGamePlayMakeGhost.TryRead, host, guest);
        }

        await FinishedAsync(0, host, guest);

        // A lost mission pays 10 experience and 15 gold.
        var result = await ResultAsync(host, guest);
        foreach (var slot in new[] { 0, 1 })
        {
            Assert.Equal([new ResultBonus(ResultBonus.AccessoryType, 1, 1)], result.Slots[slot].Bonuses);
        }

        Assert.Equal((11u, 16u), await PaidAsync(host));
        Assert.Equal((11u, 16u), await PaidAsync(guest));
    }

    [Fact]
    public async Task ANecklaceThatExpiredWhileTheRoomWaitedNoLongerCountsWhenItsMatchStarts()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await WearNecklaceAsync(host);
        await TeamRoomAsync(host, guest);
        _time.Advance(TimeSpan.FromDays(30));

        await host.SendAsync(new PqGameSessionStartGame());

        await GradeToldAsync(0, host, guest);
        await EveryoneStartsAsync(host, guest);
        await guest.SendAsync(new PcGamePlayGiveUp());
        Assert.Empty((await ResultAsync(host, guest)).Slots[0].Bonuses);
        Assert.Equal((60u, 180u), await PaidAsync(host));
    }

    [Fact]
    public async Task ARoomKeepsItsGradeThroughAMatchAndTakesItsNewHostsOnceItWaitsAgain()
    {
        var services = Services(time: _time, characters: _characters);
        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var enemy = await ArriveAsync(services, ChannelId, "Rồng");
        await using var ally = await ArriveAsync(services, ChannelId, "Linh");
        await WearNecklaceAsync(host);
        await TeamRoomAsync(host, enemy, ally);
        await StartedAsync(host, host, enemy, ally);

        await host.SendAsync(new PqGameSessionLeave(0, Reason: 0));
        await enemy.SendAsync(new PcGamePlayGiveUp());

        // The host left and the enemy gave up, so the ally won, in the room the match started in.
        var told = await UntilAsync(ally, PcGameSessionEndGame.RegistryId);
        Assert.DoesNotContain(PcGameSessionUpdateRoomGrade.RegistryId, told.Select(Id));
        var result = PcGameSessionEndGame.TryRead(told[^1]).Packet!.Result;
        Assert.Contains(result.Slots, row => row.Bonuses.SequenceEqual([new ResultBonus(ResultBonus.AccessoryType, 6, 18)]));

        // The pay is kept after the result is sent, and the ally is told once it is.
        await UntilAsync(ally, PcUpdateExp.RegistryId);
        Assert.Equal((66u, 198u), await PaidAsync(ally));

        // Nobody picks a card, so the room waits again when the time for it is over.
        _time.Advance(TimeSpan.FromMinutes(10));
        var graded = await UntilAsync(ally, PcGameSessionUpdateRoomGrade.RegistryId);
        Assert.Equal(new PcGameSessionUpdateRoomGrade(0), PcGameSessionUpdateRoomGrade.TryRead(graded[^1]).Packet);
    }

    // Puts a necklace that lasts 30 days from now on one of a player's characters.
    private async Task<StoredItem> WearNecklaceAsync(Player player, int position = 0, byte ability = AbilityTypes.SuperRoom) =>
        Assert.Single((await _characters.GrantAsync(
            player.CharacterIds[position],
            [new ItemGrant(SessionHarness.NecklaceId, 1, Days: 30, WornAs: 12, 0, 0, 0) { Options = new OptionList([new ItemOption(ability, 1)]) }],
            _time.GetUtcNow(),
            Cancel)).Items);

    private async Task MoveAsync(Player player, StoredItem item, ItemPlace from, ItemPlace to)
    {
        var account = (await _characters.FindByIdAsync(player.CharacterIds[0], Cancel))!.AccountId;
        await player.SendAsync(new PqMoveInventoryItem(
            account, InventoryTypeIds.Of(0, from.Kind), item.ItemUid, from.Position, item.Details.ItemId, InventoryTypeIds.Of(0, to.Kind), to.Position, 0));
    }

    private async Task<(uint Experience, uint Gold)> PaidAsync(Player player)
    {
        var info = (await _characters.FindByIdAsync(player.CharacterIds[0], Cancel))!.Info;
        return (info.CurrentExperience, info.Gold);
    }

    // Every packet the player is sent, up to the first with this id.
    private static async Task<List<byte[]>> UntilAsync(Player player, uint registryId)
    {
        var told = new List<byte[]>();
        do
        {
            told.Add(await player.Client.ReceiveBodyAsync());
        }
        while (Id(told[^1]) != registryId);

        return told;
    }

    private static uint Id(byte[] body) => BinaryPrimitives.ReadUInt32LittleEndian(body);

    private static Task GradeToldAsync(byte grade, params Player[] players) =>
        EveryoneToldAsync(new PcGameSessionUpdateRoomGrade(grade), PcGameSessionUpdateRoomGrade.TryRead, players);

    private static async Task<byte> ListedGradeAsync(Player watcher) =>
        Assert.Single((await watcher.ReceiveAsync<PcLobbyUpdateRoomList>(PcLobbyUpdateRoomList.TryRead)).Changes).Room!.Grade;

    // The host left, and the player is the new one.
    private static async Task HandedOverAsync(Player newHost)
    {
        await newHost.ReceiveAsync<PcGameSessionUpdateSlot>(PcGameSessionUpdateSlot.TryRead);
        await newHost.ReceiveAsync<PcGameSessionReady>(PcGameSessionReady.TryRead);
        await newHost.ReceiveAsync<PcGameSessionUpdateOption>(PcGameSessionUpdateOption.TryRead);
    }

    private static async Task EveryoneStartsAsync(params Player[] players)
    {
        foreach (var player in players)
        {
            await player.ReceiveAsync<PcGameSessionStartGame>(PcGameSessionStartGame.TryRead);
        }
    }

    // The result every player is told, once each has been paid.
    private static async Task<GameResult> ResultAsync(params Player[] players)
    {
        var results = new List<GameResult>();
        foreach (var player in players)
        {
            await player.ReceiveAsync<PcResultSetReward>(PcResultSetReward.TryRead);
            results.Add((await player.ReceiveAsync<PcGameSessionEndGame>(PcGameSessionEndGame.TryRead)).Result);
        }

        await players[0].ReceiveAsync<PcUpdateExp>(PcUpdateExp.TryRead);
        return results[0];
    }
}

using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.SoulMates;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

public sealed class SoulMateMatchFlowTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnExistingSoulMateIsToldOnlyOfACommittedLevelIncrease(bool levelOnCard)
    {
        var characters = new InMemoryCharacterStore();
        var soulMates = new InMemorySoulMateStore(characters);
        var rewards = SessionHarness.ShippedRewardOptions();
        rewards.TeamMatchExperience = levelOnCard ? 40u : 200u;
        rewards.CardGoldWeight = 0;
        rewards.CardExperienceWeight = 1;
        rewards.CardExperienceFloor = 240;
        var services = SessionHarness.Services(requireRegistration: false, characterStore: characters,
            soulMateStore: soulMates, channelOptions: Channels(), rewardOptions: rewards);

        await using var host = await ArriveAsync(services, ChannelId, "Kimi");
        await using var guest = await ArriveAsync(services, ChannelId, "Rồng");
        await using var watcher = await ArriveAsync(services, OtherChannelId, "Linh");
        var hostId = Assert.Single(host.CharacterIds);
        var watcherId = Assert.Single(watcher.CharacterIds);
        Assert.Equal(SoulMateOutcome.Invited, (await soulMates.InviteAsync(hostId, "Linh", static _ => true, Cancel)).Outcome);
        Assert.Equal(SoulMateOutcome.Accepted, (await soulMates.AnswerAsync(watcherId, hostId, true, static _ => true, Cancel)).Outcome);

        await EnterLobbyAsync(watcher);
        var mate = Assert.Single((await watcher.ReceiveAsync(PcSoulMateAddSoulMate.TryRead)).MateInfos);
        Assert.Equal((hostId, (ushort)1), (mate.MateId, mate.MateLevel));

        await TeamRoomAsync(host, guest);
        await StartedAsync(host, host, guest);
        await guest.SendAsync(new PcGamePlayGiveUp());
        foreach (var player in (Player[])[host, guest])
        {
            await player.ReceiveAsync(PcResultSetReward.TryRead);
            await player.ReceiveAsync(PcGameSessionEndGame.TryRead);
        }

        var baseExperience = await host.ReceiveAsync(PcUpdateExp.TryRead);
        Assert.Equal(levelOnCard ? (ushort)1 : (ushort)2, baseExperience.Level);
        await host.ReceiveAsync(PcUpdateMoney.TryRead);
        foreach (var location in (string[])["Room", "Game", "Result"])
        {
            Assert.Equal(new PcSoulMateTellLogInOut(hostId, location, string.Empty, true),
                await watcher.ReceiveAsync(PcSoulMateTellLogInOut.TryRead));
        }

        if (levelOnCard)
        {
            await QuietAsync(watcher);
            await host.SendAsync(new PqResultSelectCard(5, 0));
            await EveryoneToldAsync(new PrResultSelectCard(5, 0), PrResultSelectCard.TryRead, host, guest);
            Assert.Equal((ushort)2, (await host.ReceiveAsync(PcUpdateExp.TryRead)).Level);
        }

        Assert.Equal(new PcSoulMateUpdateMateInfo(mate with { MateLevel = 2 }, string.Empty, 1),
            await watcher.ReceiveAsync(PcSoulMateUpdateMateInfo.TryRead));
        await QuietAsync(watcher);
    }
}

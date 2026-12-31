using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Sessions;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;
using static OpenTaan.Tests.GameServer.Matching;
using static OpenTaan.Tests.GameServer.Playing;

namespace OpenTaan.Tests.GameServer;

/// <summary>Emotions shown together in a waiting room, through real sessions. Every quest is invented.</summary>
public sealed class QuestEmotionFlowTests
{
    private const uint Together = 91;
    private const uint Other = 92;

    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EnoughPlayersWhoJustSpokeCountForEachThatReportsItAndTheReportersOwnLineMayStillBeOnItsWay()
    {
        var server = new EmotionServer(players: 3);
        await using var host = await server.PlayerAsync("Kimi");
        await using var second = await server.PlayerAsync("Rong");
        await using var third = await server.PlayerAsync("Linh");
        await TeamRoomAsync(host, second, third);
        await SpeakAsync(host, host, second, third);
        server.Time.Advance(Window - TimeSpan.FromMilliseconds(1));
        await SpeakAsync(second, host, second, third);

        // The third player's client reports before it sends the line that completed the count.
        await third.SendAsync(Smiling());
        await CountedAsync(third, count: 1);
        await SpeakAsync(third, host, second, third);
        await host.SendAsync(Smiling());
        await CountedAsync(host, count: 1);
        await QuietAsync(host, second, third);

        // Nothing was counted for the one whose client said nothing.
        Assert.Empty((await server.QuestsAsync(second.CharacterIds[0]))[0].Counts);
    }

    [Fact]
    public async Task TheSameLinesNeverCountTwiceAndTheQuestIsFinishedOnceDoneAsOftenAsItAsks()
    {
        var server = new EmotionServer(players: 2);
        await using var host = await server.PlayerAsync("Kimi");
        await using var guest = await server.PlayerAsync("Rong");
        await TeamRoomAsync(host, guest);
        await SpeakAsync(guest, host, guest);
        await host.SendAsync(Smiling());
        await CountedAsync(host, count: 1);

        await host.SendAsync(Smiling());
        await QuietAsync(host);

        server.Time.Advance(TimeSpan.FromMinutes(3));
        await SpeakAsync(guest, host, guest);
        await host.SendAsync(Smiling());
        await CountedAsync(host, count: 2);
        Assert.Equal(new QcComplete(0, Together), await host.ReceiveAsync<QcComplete>(QcComplete.TryRead));

        server.Time.Advance(TimeSpan.FromMinutes(3));
        await SpeakAsync(guest, host, guest);
        await host.SendAsync(Smiling());
        await QuietAsync(host, guest);
    }

    [Fact]
    public async Task APlayerWithTwoCharactersCountsAsTwoAndEachCharacterHasItsOwnQuest()
    {
        var server = new EmotionServer(players: 3);
        await using var pair = await server.PlayerAsync("Kimi", "Rong");
        await using var guest = await server.PlayerAsync("Linh");
        await TeamRoomAsync(pair, guest);

        await pair.SendAsync(Smiling(slot: 1));
        await QuietAsync(pair);
        await SpeakAsync(guest, pair, guest);
        await pair.SendAsync(Smiling(slot: 1));
        await CountedAsync(pair, count: 1, slot: 1);
        await pair.SendAsync(Smiling(slot: 0));
        await CountedAsync(pair, count: 1, slot: 0);

        await SpeakAsync(pair, pair, guest);
        await guest.SendAsync(Smiling());
        await CountedAsync(guest, count: 1);
        await QuietAsync(pair, guest);
    }

    [Fact]
    public async Task TooFewPlayersLinesLongAgoAndThoseOfAPlayerWhoLeftDoNotCount()
    {
        var server = new EmotionServer(players: 3);
        await using var host = await server.PlayerAsync("Kimi");
        await using var second = await server.PlayerAsync("Rong");
        await using var third = await server.PlayerAsync("Linh");
        var room = await TeamRoomAsync(host, second, third);

        await SpeakAsync(second, host, second, third);
        await host.SendAsync(Smiling());
        await QuietAsync(host);

        await SpeakAsync(third, host, second, third);
        server.Time.Advance(Window);
        await host.SendAsync(Smiling());
        await QuietAsync(host);

        await SpeakAsync(second, host, second, third);
        await SpeakAsync(third, host, second, third);
        await third.SendAsync(new PqGameSessionLeave(room, Reason: 0));
        await UntilQuietAsync(third);
        await UntilQuietAsync(host);
        await host.SendAsync(Smiling());
        await QuietAsync(host);
        Assert.Empty((await server.QuestsAsync(host.CharacterIds[0]))[0].Counts);
    }

    [Theory]
    [InlineData(0, Together, QuestEmotion.Cry)]
    [InlineData(0, Other, QuestEmotion.Smile)]
    [InlineData(0, 999, QuestEmotion.Smile)]
    [InlineData(1, Together, QuestEmotion.Smile)]
    [InlineData(255, Together, QuestEmotion.Smile)]
    public async Task AReportOfAnotherEmotionQuestOrSlotDoesNotCount(byte slot, uint questId, QuestEmotion emotion)
    {
        var server = new EmotionServer(players: 2);
        await using var host = await server.PlayerAsync("Kimi");
        await using var guest = await server.PlayerAsync("Rong");
        await TeamRoomAsync(host, guest);
        await SpeakAsync(guest, host, guest);

        await host.SendAsync(new PcQuestEmotion(slot, questId, 2, emotion));
        await QuietAsync(host);

        // The lines are still good for a report that is right.
        await host.SendAsync(Smiling());
        await CountedAsync(host, count: 1);
    }

    [Fact]
    public async Task AnEmotionCountsOnlyInARoomThatWaits()
    {
        var server = new EmotionServer(players: 2);
        await using var pair = await server.PlayerAsync("Kimi", "Rong");
        await pair.SendAsync(Smiling());
        await QuietAsync(pair);

        await using var guest = await server.PlayerAsync("Linh");
        await TeamRoomAsync(pair, guest);
        await StartedAsync(pair, pair, guest);
        await SpeakAsync(guest, pair, guest);
        await pair.SendAsync(Smiling());

        await QuietAsync(pair, guest);
    }

    private static PcQuestEmotion Smiling(byte slot = 0) => new(slot, Together, RoomSlot: 2, QuestEmotion.Smile);

    private static async Task CountedAsync(Player player, ushort count, byte slot = 0) =>
        Assert.Equal(new QcObjectiveUpdate(slot, Together, 1, count, 0, 0), await player.ReceiveAsync<QcObjectiveUpdate>(QcObjectiveUpdate.TryRead));

    // A line in the room, which everyone there is sent, the speaker too.
    private static async Task SpeakAsync(Player speaker, params Player[] room)
    {
        await speaker.SendAsync(new PcChatMsg(new ChatMsg(ChatType.Room, speaker.PlayerId, speaker.CharacterIds[0], string.Empty, ":)", "x", string.Empty)));
        foreach (var player in room)
        {
            Assert.Equal(":)", (await player.ReceiveAsync<PcChatMsg>(PcChatMsg.TryRead)).Message.Text);
        }
    }

    private sealed class EmotionServer
    {
        private readonly InMemoryCharacterStore _characters = new();
        private readonly QuestCatalog _quests;
        private readonly SessionServices _services;

        public EmotionServer(ushort players)
        {
            var rooms = SessionHarness.ShippedRoomOptions();
            _quests = new QuestCatalog(
            [
                new QuestDefinition(Together, "Together", "Smile together.")
                {
                    Goals = [new ReachLevelGoal(1), new ShowEmotionGoal(QuestEmotion.Smile, players, 2)],
                    Rewards = [new GoldReward(5)],
                },
                new QuestDefinition(Other, "Other", "Win.") { Goals = [new KillGoal(1)], Rewards = [new GoldReward(5)] },
            ],
            SessionHarness.TestItems,
            rooms);
            _services = SessionHarness.Services(requireRegistration: false, characterStore: _characters, channelOptions: Channels(),
                roomOptions: rooms, time: Time, quests: _quests);
        }

        public ManualTime Time { get; } = new();

        // Gives each character the quests it would have received on entering the lobby.
        public async Task<Player> PlayerAsync(params string[] names)
        {
            var player = await ArriveAsync(_services, ChannelId, names);
            foreach (var characterId in player.CharacterIds)
            {
                await QuestsAsync(characterId);
            }

            return player;
        }

        public async Task<IReadOnlyList<StoredQuest>> QuestsAsync(uint characterId) =>
            (await _characters.GiveDueAsync(characterId, _quests, new ClientClock(Time), Time.GetUtcNow(), Cancel))!.Quests;
    }
}

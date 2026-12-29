using OpenTaan.GameServer;
using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Rankings;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Friends;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    [Fact]
    public async Task ACharacterNoOneIsPlayingIsShownWholeOnTheAskersGameConnection()
    {
        var store = new InMemoryCharacterStore();
        var rankings = new InMemoryRankingStore(store);
        AppearanceSlot[] parts = new AppearanceSlot[AppearanceSlot.Count];
        parts[1] = new AppearanceSlot(110_001, 3, 0, 7);
        parts[AppearanceSlot.Count - 1] = new AppearanceSlot(160_001, 0, 0, 1);
        var created = (await store.CreateAsync(9001, "Hanh", id => new Character(
            9001,
            new CharacterInfo(id, "Hanh", 7, 2_500, 2_000, 3_000, 123_456, Gender.Female, 0, 0, 77, 5, 10, 4, 3, 2, 1, string.Empty),
            Character.AppearanceOf(Gender.Female, id, 7, parts)), TestContext.Current.CancellationToken)).Character!;
        await rankings.UpdateAsync(DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken);
        var offline = created with { Info = created.Info with { RankPlacement = 1, RankScore = 2_500 } };
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false, characterStore: store, rankingStore: rankings);
        await using var asker = await server.ConnectAsync();
        await using var messenger = await BindMessengerAndReadMailAsync(server, asker, await EnterMessengerLobbyAsync(asker, "Linh"));

        // Its whole record, gold and its place in the ranking and all, as the reference sessions show one. The question came
        // on the messenger, and the answer comes on the game connection alone.
        await messenger.SendAsync(new PqUserInfo(offline.CharacterId));
        Assert.Equal(Shown(offline), await asker.ReceiveAsync(PrUserInfo.TryRead));

        await CheckMessengerQuietAsync(messenger);
        await CheckGameConnectionQuietAsync(asker);
    }

    [Fact]
    public async Task APlayerIsShownAsKeptWhetherHiddenFromFriendsOrNotAndSoIsTheAsker()
    {
        var store = new ScriptedCharacterStore();
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false, characterStore: store);
        await using var asker = await server.ConnectAsync();
        await using var other = await server.ConnectAsync();
        // In two lobbies, so neither connection is told of the other's player.
        var askerLogin = await EnterMessengerLobbyAsync(asker, "Linh");
        var otherLogin = await EnterMessengerLobbyAsync(other, "Hanh", channelId: 2);
        await using var messenger = await BindMessengerAndReadMailAsync(server, asker, askerLogin);
        await using var otherMessenger = await BindMessengerAndReadMailAsync(server, other, otherLogin);

        await messenger.SendAsync(new PqUserInfo(otherLogin.CharacterId));
        Assert.Equal(Shown(await store.CharacterAsync("Hanh")), await asker.ReceiveAsync(PrUserInfo.TryRead));

        // Showing a player as offline to friends hides where it is, and this says nothing of that.
        await otherMessenger.SendAsync(new PqMyStateChange(true));
        await other.ReceiveAsync(PrMyStateChange.TryRead);
        await messenger.SendAsync(new PqUserInfo(otherLogin.CharacterId));
        Assert.Equal(Shown(await store.CharacterAsync("Hanh")), await asker.ReceiveAsync(PrUserInfo.TryRead));

        await messenger.SendAsync(new PqUserInfo(askerLogin.CharacterId));
        Assert.Equal(Shown(await store.CharacterAsync("Linh")), await asker.ReceiveAsync(PrUserInfo.TryRead));

        await CheckMessengerQuietAsync(messenger);
        await CheckGameConnectionQuietAsync(asker);
    }

    [Fact]
    public async Task NoSuchCharacterAndAStoreThatCannotBeReadAreEachAnsweredOnceAsNotFound()
    {
        var store = new ScriptedCharacterStore();
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false, characterStore: store);
        await using var asker = await server.ConnectAsync();
        var login = await EnterMessengerLobbyAsync(asker, "Linh");
        await using var messenger = await BindMessengerAndReadMailAsync(server, asker, login);

        // The client asks again only once it is answered, so these are answered too.
        foreach (var characterId in (uint[])[0, login.CharacterId + 1])
        {
            await messenger.SendAsync(new PqUserInfo(characterId));
            Assert.Equal(PrUserInfo.NotFound, await asker.ReceiveAsync(PrUserInfo.TryRead));
        }

        store.FailNextLookups(1);
        await messenger.SendAsync(new PqUserInfo(login.CharacterId));
        Assert.Equal(PrUserInfo.NotFound, await asker.ReceiveAsync(PrUserInfo.TryRead));

        await messenger.SendAsync(new PqUserInfo(login.CharacterId));
        Assert.Equal(Shown(await store.CharacterAsync("Linh")), await asker.ReceiveAsync(PrUserInfo.TryRead));

        await CheckMessengerQuietAsync(messenger);
        await CheckGameConnectionQuietAsync(asker);
    }

    [Fact]
    public async Task AnAnswerStillSoughtWhenTheServerClosesTheMessengerArrivesOnTheGameConnection()
    {
        var store = new ScriptedCharacterStore();
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false, characterStore: store);
        await using var asker = await server.ConnectAsync();
        await using var other = await server.ConnectAsync();
        var askerLogin = await EnterMessengerLobbyAsync(asker, "Linh");
        var otherLogin = await EnterMessengerLobbyAsync(other, "Hanh", channelId: 2);
        await using var messenger = await BindMessengerAndReadMailAsync(server, asker, askerLogin);

        store.LookupGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await messenger.SendAsync(new PqUserInfo(otherLogin.CharacterId));
        await store.LookupWaiting.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Deleting the character the messenger was opened for closes the messenger, while the
        // login goes on. The client still waits for its answer.
        await asker.SendAsync(new PqDelCharacter(0, askerLogin.CharacterId));
        Assert.Equal(DeleteCharacterStatus.Deleted, (await asker.ReceiveAsync(PrDelCharacter.TryRead)).Status);
        store.LookupGate.SetResult();

        Assert.Equal(Shown(await store.CharacterAsync("Hanh")), await asker.ReceiveAsync(PrUserInfo.TryRead));
        Assert.True(await messenger.IsClosedByServerAsync());
        await CheckGameConnectionQuietAsync(asker);
    }

    // A character as this server shows it, with no guild while there are none.
    private static PrUserInfo Shown(Character character) => new(character.Info, character.Appearance, string.Empty, 0);
}

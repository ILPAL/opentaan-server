using OpenTaan.GameServer;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.Tests.GameServer;

public sealed partial class GameListenerTests
{
    [Fact]
    public async Task RoomPacketsUseTheLoginIdOnlyForThePlayerWhoLoggedInWithIt()
    {
        await using var server = await RunningServer.StartAsync(new GameServerOptions(), requireRegistration: false);
        await using var host = await server.ConnectAsync();
        var hostLogin = await EnterMessengerLobbyAsync(host, "Linh");
        await host.SendAsync(new PqGameSessionCreate(Playing.Requested(), Playing.Report));
        var hostInit = await host.ReceiveAsync(PcGameSessionInit.TryRead);
        Assert.Equal(hostLogin.PlayerId, hostInit.Slots[0].Occupant!.PlayerId);
        Assert.Equal(new GameSessionOption(hostLogin.PlayerId, hostLogin.PlayerId), hostInit.Option);

        await using var guest = await server.ConnectAsync();
        var guestLogin = await EnterMessengerLobbyAsync(guest, "Hanh");
        await guest.SendAsync(new PqGameSessionEnter(hostInit.Room.RoomNumber, string.Empty, Playing.Report));
        var guestInit = await guest.ReceiveAsync(PcGameSessionInit.TryRead);
        var guestAdded = await host.ReceiveAsync(PcGameSessionUpdateSlot.TryRead);
        var hostPublicId = guestInit.Slots[0].Occupant!.PlayerId;
        var guestPublicId = guestAdded.Slot.Occupant!.PlayerId;

        Assert.NotEqual(hostLogin.PlayerId, hostPublicId);
        Assert.NotEqual(guestLogin.PlayerId, guestPublicId);
        Assert.Equal(new GameSessionOption(hostPublicId, hostPublicId), guestInit.Option);
        Assert.Equal(guestLogin.PlayerId, guestInit.Slots[2].Occupant!.PlayerId);

        await guest.SendAsync(new PqGameSessionChangeTeam(1));
        Assert.Equal(guestLogin.PlayerId, (await guest.ReceiveAsync(PcGameSessionChangeTeam.TryRead)).PlayerId);
        Assert.Equal(guestPublicId, (await host.ReceiveAsync(PcGameSessionChangeTeam.TryRead)).PlayerId);

        await guest.SendAsync(new PqGameSessionReady(true));
        Assert.Equal(new PcGameSessionReady(guestLogin.PlayerId, true), await guest.ReceiveAsync(PcGameSessionReady.TryRead));
        Assert.Equal(new PcGameSessionReady(guestPublicId, true), await host.ReceiveAsync(PcGameSessionReady.TryRead));

        await host.SendAsync(new PqGameSessionLeave(hostInit.Room.RoomNumber, 0));
        await host.ReceiveAsync(PrGameSessionLeave.TryRead);
        Assert.Equal(SlotChange.Vacated, (await guest.ReceiveAsync(PcGameSessionUpdateSlot.TryRead)).Change);
        Assert.Equal(new PcGameSessionReady(guestLogin.PlayerId, false), await guest.ReceiveAsync(PcGameSessionReady.TryRead));
        var newHost = await guest.ReceiveAsync(PcGameSessionUpdateOption.TryRead);
        Assert.Equal(new GameSessionOption(guestLogin.PlayerId, guestLogin.PlayerId), newHost.Option);
    }
}

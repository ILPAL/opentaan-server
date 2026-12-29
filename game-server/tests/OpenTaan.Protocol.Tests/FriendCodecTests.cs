using OpenTaan.Protocol;
using OpenTaan.Protocol.Friends;

namespace OpenTaan.Tests.Protocol;

/// <summary>Friend packet bodies written from the wire layouts with invented data.</summary>
public sealed class FriendCodecTests
{
    private const uint RecordId = 0x08172635;
    private const uint CharacterId = 0x10203040;
    private const uint GroupId = 0x41424344;

    [Fact]
    public void ListSyncStartsWithAnEmptyPacketAndCarriesInlineEntries()
    {
        Check(new PcFriendFirst(), Encoded.UInt32(0x220F0513), PcFriendFirst.TryRead);

        byte[] list = [.. Encoded.UInt32(0x1D1704A7), .. Encoded.UInt32(2), .. FriendRow(0), .. FriendRow(1)];
        var online = Friend(isOnline: true);
        var offline = Friend(isOnline: false);
        Assert.Equal(list, Encoded.Bytes(new PcFriendList([online, offline]).Write));
        Assert.Equal([online, offline], PcFriendList.TryRead(list).Packet!.Friends);

        byte[] empty = [.. Encoded.UInt32(0x1D1704A7), .. Encoded.UInt32(0)];
        Assert.Equal(empty, Encoded.Bytes(new PcFriendList([]).Write));
        Assert.Empty(PcFriendList.TryRead(empty).Packet!.Friends);
        Assert.Equal(PacketError.CountOutOfRange, PcFriendList.TryRead(list[..8]).Error);
    }

    [Fact]
    public void PresenceUsesZeroForOnlineAndOneForOffline()
    {
        byte[] online = [.. Encoded.UInt32(0x223C050C), .. Encoded.UInt32(CharacterId), 0, .. Encoded.Utf16("Lobby")];
        byte[] offline = [.. Encoded.UInt32(0x223C050C), .. Encoded.UInt32(CharacterId), 1, .. Encoded.Utf16(string.Empty)];

        Check(new PcFriendState(CharacterId, true, "Lobby"), online, PcFriendState.TryRead);
        Check(new PcFriendState(CharacterId, false, string.Empty), offline, PcFriendState.TryRead);
    }

    [Fact]
    public void AddUsesANameAndItsReplyCarriesTheStatusAndInlineFriend()
    {
        byte[] request = [.. Encoded.UInt32(0x17F00422), .. Encoded.Utf16("Rồng")];
        byte[] reply = [.. Encoded.UInt32(0x17FA0423), 1, .. FriendRow(0)];

        Check(new PqAddFriend("Rồng"), request, PqAddFriend.TryRead);
        Check(new PrAddFriend(AddFriendResult.Pending, Friend(isOnline: true)), reply, PrAddFriend.TryRead);
    }

    [Theory]
    [InlineData(AddFriendResult.Success, 0)]
    [InlineData(AddFriendResult.Pending, 1)]
    [InlineData(AddFriendResult.NoSuchCharacter, 2)]
    [InlineData(AddFriendResult.SelfAdd, 3)]
    [InlineData(AddFriendResult.AlreadyFriends, 4)]
    [InlineData(AddFriendResult.ListFull, 5)]
    [InlineData(AddFriendResult.Failed, 6)]
    public void AReplyCarriesTheNumberTheClientHasAMessageFor(AddFriendResult result, byte number)
    {
        var reply = new PrAddFriend(result, Friend(isOnline: true));
        byte[] body = [.. Encoded.UInt32(0x17FA0423), number, .. FriendRow(0)];

        Check(reply, body, PrAddFriend.TryRead);
    }

    [Theory]
    [InlineData(FriendStatus.Normal, 0)]
    [InlineData(FriendStatus.Blocked, 4)]
    [InlineData(FriendStatus.Pending, 6)]
    public void AnEntryCarriesTheNumberTheClientMarksItBy(FriendStatus status, byte number)
    {
        // The registry id, the count, the entry's two ids, its two texts, then whether it is offline.
        const int StatusAt = (4 * sizeof(uint)) + (sizeof(uint) + (4 * sizeof(char))) + (sizeof(uint) + (6 * sizeof(char))) + 1;

        var body = Encoded.Bytes(new PcFriendList([Friend(isOnline: true) with { Status = status }]).Write);

        Assert.Equal(number, body[StatusAt]);
        Assert.Equal(status, Assert.Single(PcFriendList.TryRead(body).Packet!.Friends).Status);
    }

    [Fact]
    public void AdmissionPromptAndAnswerCarryTheRequestersIdentity()
    {
        byte[] prompt = [.. Encoded.UInt32(0x327E0611), .. Encoded.UInt32(CharacterId), .. Encoded.Utf16("Rồng")];
        byte[] answer = [.. Encoded.UInt32(0x328D0612), 1, .. Encoded.UInt32(CharacterId), .. Encoded.Utf16("Rồng")];

        Check(new PqAdmitAddFriend(CharacterId, "Rồng"), prompt, PqAdmitAddFriend.TryRead);
        Check(new PrAdmitAddFriend(true, CharacterId, "Rồng"), answer, PrAdmitAddFriend.TryRead);
        Assert.Equal(PacketError.TrailingBytes, PrAdmitAddFriend.TryRead([.. answer, 0]).Error);
    }

    [Fact]
    public void DeleteAndBlockDistinguishTheCharacterFromTheListEntry()
    {
        byte[] delete = [.. Encoded.UInt32(0x184B042E), .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(RecordId)];
        byte[] deleted = [.. Encoded.UInt32(0x1855042F), 0, .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(RecordId)];
        byte[] block = [.. Encoded.UInt32(0x22470504), .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(RecordId), 1];
        byte[] blocked = [.. Encoded.UInt32(0x22530505), 0, .. Encoded.UInt32(CharacterId), 1];

        Check(new PqDelFriend(CharacterId, RecordId), delete, PqDelFriend.TryRead);
        Check(new PrDelFriend(0, CharacterId, RecordId), deleted, PrDelFriend.TryRead);
        Check(new PqBlockFriend(CharacterId, RecordId, true), block, PqBlockFriend.TryRead);
        Check(new PrBlockFriend(0, CharacterId, true), blocked, PrBlockFriend.TryRead);
    }

    [Fact]
    public void StateChangeAndItsReplyCarryOneByteSetWhileHidden()
    {
        byte[] hide = [.. Encoded.UInt32(0x2DF305CE), 1];
        byte[] show = [.. Encoded.UInt32(0x2DF305CE), 0];
        byte[] hidden = [.. Encoded.UInt32(0x2E0105CF), 1];
        byte[] shown = [.. Encoded.UInt32(0x2E0105CF), 0];

        Check(new PqMyStateChange(true), hide, PqMyStateChange.TryRead);
        Check(new PqMyStateChange(false), show, PqMyStateChange.TryRead);
        Check(new PrMyStateChange(true), hidden, PrMyStateChange.TryRead);
        Check(new PrMyStateChange(false), shown, PrMyStateChange.TryRead);
        Assert.Equal(PacketError.UnexpectedValue, PqMyStateChange.TryRead([.. Encoded.UInt32(0x2DF305CE), 2]).Error);
        Assert.Equal(PacketError.TrailingBytes, PrMyStateChange.TryRead([.. hidden, 0]).Error);
    }

    private static FriendInfo Friend(bool isOnline) =>
        new(RecordId, CharacterId, "Rồng", "Orchid", isOnline, FriendStatus.Blocked, GroupId, "Lobby", true, 21);

    private static byte[] FriendRow(byte offline) =>
    [
        .. Encoded.UInt32(RecordId), .. Encoded.UInt32(CharacterId), .. Encoded.Utf16("Rồng"), .. Encoded.Utf16("Orchid"),
        offline, 4, .. Encoded.UInt32(GroupId), .. Encoded.Utf16("Lobby"), 1, .. Encoded.UInt32(21),
    ];

    private delegate PacketReadResult<T> Decode<T>(ReadOnlySpan<byte> body) where T : class;

    private static void Check<T>(T packet, byte[] expected, Decode<T> read) where T : class, IPacket
    {
        Assert.Equal(expected, Encoded.Bytes(packet.Write));
        Assert.Equal(packet, read(expected).Packet);
    }
}

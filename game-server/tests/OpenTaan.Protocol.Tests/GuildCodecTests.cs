using OpenTaan.Protocol;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.Guilds;

namespace OpenTaan.Tests.Protocol;

public sealed class GuildCodecTests
{
    private const uint GuildId = 0x01020304;
    private const uint GroupId = 0x11121314;
    private const uint CharacterId = 0x21222324;
    private const string Name = "Rồng";

    private static readonly GuildGroup Masters = new(GroupId, "Chủ guild", GuildRights.HandOver | GuildRights.EditNotice | GuildRights.Invite);
    private static readonly GuildGroup Members = new(0x15161718, "Thành viên", GuildRights.None);
    private static readonly GuildMember Master = new(CharacterId, GroupId, Name, 0x25262728);
    private static readonly GuildMember Member = new(0x292A2B2C, 0x15161718, "Kimi", 0x2D2E2F30);

    private static readonly GuildInfo Guild = new(GuildId, "Sao", "Chào", CharacterId, [Masters, Members], [Master, Member]);

    private static readonly byte[] GuildBytes =
    [
        .. Encoded.UInt32(0x112B0381), .. Encoded.UInt32(GuildId), .. Encoded.Utf16("Sao"), .. Encoded.Utf16("Chào"), .. Encoded.UInt32(CharacterId),
        .. Encoded.UInt32(2),
        .. Encoded.UInt32(GroupId), .. Encoded.Utf16("Chủ guild"), 0x91,
        .. Encoded.UInt32(0x15161718), .. Encoded.Utf16("Thành viên"), 0x00,
        .. Encoded.UInt32(2),
        .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(GroupId), .. Encoded.Utf16(Name), .. Encoded.UInt32(0x25262728),
        .. Encoded.UInt32(0x292A2B2C), .. Encoded.UInt32(0x15161718), .. Encoded.Utf16("Kimi"), .. Encoded.UInt32(0x2D2E2F30),
    ];

    [Fact]
    public void FoundingAndInvitingFollowEachPacketsOwnOrder()
    {
        Check(new PqMakeGuild(Name), [.. Encoded.UInt32(0x18900434), .. Encoded.Utf16(Name)], PqMakeGuild.TryRead);
        Check(new PrMakeGuild(MakeGuildResult.NameTaken), [.. Encoded.UInt32(0x189A0435), .. Encoded.UInt32(4)], PrMakeGuild.TryRead);
        Check(new PqInvitingGuild(Name, GuildId),
            [.. Encoded.UInt32(0x2F5D05FE), .. Encoded.Utf16(Name), .. Encoded.UInt32(GuildId)], PqInvitingGuild.TryRead);
        Check(new PrInvitingGuild(InviteToGuildResult.InAnotherGuild), [.. Encoded.UInt32(0x2F6B05FF), .. Encoded.UInt32(3)], PrInvitingGuild.TryRead);
        Check(new PcInvitingGuild(GuildId, Name, "Sao"),
            [.. Encoded.UInt32(0x2E9905F0), .. Encoded.UInt32(GuildId), .. Encoded.Utf16(Name), .. Encoded.Utf16("Sao")], PcInvitingGuild.TryRead);
        Check(new PaInvitingGuild(GuildId, true), [.. Encoded.UInt32(0x2E7D05EE), .. Encoded.UInt32(GuildId), 1], PaInvitingGuild.TryRead);
        Check(new PcInvitedGuild(GuildInvitationResult.YouLeftGuildLately), [.. Encoded.UInt32(0x2843057B), .. Encoded.UInt32(105)], PcInvitedGuild.TryRead);
    }

    [Fact]
    public void RunningAGuildNamesTheGroupAndTheCharacterApart()
    {
        Check(new PqQuitGuild(GroupId, CharacterId),
            [.. Encoded.UInt32(0x19A00459), .. Encoded.UInt32(GroupId), .. Encoded.UInt32(CharacterId)], PqQuitGuild.TryRead);
        Check(new PrQuitGuild(QuitGuildResult.IsMaster, CharacterId),
            [.. Encoded.UInt32(0x19AA045A), .. Encoded.UInt32(3), .. Encoded.UInt32(CharacterId)], PrQuitGuild.TryRead);
        Check(new PqSetGuildMaster(CharacterId), [.. Encoded.UInt32(0x343D064E), .. Encoded.UInt32(CharacterId)], PqSetGuildMaster.TryRead);
        Check(new PrSetGuildMaster(SetGuildMasterResult.Failed), [.. Encoded.UInt32(0x344C064F), .. Encoded.UInt32(1)], PrSetGuildMaster.TryRead);
        Check(new PqGuildMemberGrade(CharacterId, true), [.. Encoded.UInt32(0x416606F1), .. Encoded.UInt32(CharacterId), 1], PqGuildMemberGrade.TryRead);
        Check(new PrGuildMemberGrade(GuildMemberGradeResult.OnlyMasterIsHigher),
            [.. Encoded.UInt32(0x417706F2), .. Encoded.UInt32(2)], PrGuildMemberGrade.TryRead);
        Check(new PqSetGuildMessage(Name), [.. Encoded.UInt32(0x3AE206A7), .. Encoded.Utf16(Name)], PqSetGuildMessage.TryRead);
        Check(new PrSetGuildMessage(), Encoded.UInt32(0x3AF206A8), PrSetGuildMessage.TryRead);
    }

    [Fact]
    public void WhatAMemberIsToldOfItsGuildIsLaidOutAsTheClientReadsIt()
    {
        Check(new PcUpdateGuild(Guild), [.. Encoded.UInt32(0x227F050B), .. GuildBytes], PcUpdateGuild.TryRead);
        Check(new PcUpdateGuildMessage(Name), [.. Encoded.UInt32(0x50A607D0), .. Encoded.Utf16(Name)], PcUpdateGuildMessage.TryRead);
        Check(new PcUpdateGuildRank(0x31323334, 0x35363738),
            [.. Encoded.UInt32(0x3A5D0697), .. Encoded.UInt32(0x31323334), .. Encoded.UInt32(0x35363738)], PcUpdateGuildRank.TryRead);
        Check(new PcNotifyChange(PcNotifyChange.ForgetGuild, CharacterId),
            [.. Encoded.UInt32(0x28270572), .. Encoded.UInt32(2), .. Encoded.UInt32(CharacterId)], PcNotifyChange.TryRead);
        Check(new PcAffectGP(0x41, 0x42434445), [.. Encoded.UInt32(0x13900393), 0x41, .. Encoded.UInt32(0x42434445)], PcAffectGP.TryRead);
        Check(new PcFriendLevelUpdate(CharacterId, 0x51525354, LevelUpdateList.Guild),
            [.. Encoded.UInt32(0x48450766), .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(0x51525354), 1], PcFriendLevelUpdate.TryRead);
    }

    [Fact]
    public void TheMembersOnlineAreTwoListsPairedByPosition()
    {
        var packet = new PcNotifyConnect([new OnlineGuildMember(CharacterId, "Lobby"), new OnlineGuildMember(0x292A2B2C, "Game")]);
        byte[] head = [.. Encoded.UInt32(0x2E6E05F6), .. Encoded.UInt32(2), .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(0x292A2B2C)];

        Check(packet, [.. head, .. Encoded.UInt32(2), .. Encoded.Utf16("Lobby"), .. Encoded.Utf16("Game")], PcNotifyConnect.TryRead);
        Check(new PcNotifyConnect([]), [.. Encoded.UInt32(0x2E6E05F6), .. Encoded.UInt32(0), .. Encoded.UInt32(0)], PcNotifyConnect.TryRead);

        // The client reads the place of a member past the end of a shorter second list.
        Assert.Equal(PacketError.UnexpectedValue, PcNotifyConnect.TryRead([.. head, .. Encoded.UInt32(1), .. Encoded.Utf16("Lobby")]).Error);
        Assert.NotEqual(packet, new PcNotifyConnect([.. packet.Members.Reverse()]));
    }

    [Theory]
    [InlineData(GuildRights.Invite, 0x01)]
    [InlineData(GuildRights.Expel, 0x04)]
    [InlineData(GuildRights.ChangeGrades, 0x08)]
    [InlineData(GuildRights.EditNotice, 0x10)]
    [InlineData(GuildRights.HandOver, 0x80)]
    public void EachRightIsTheBitTheClientTests(GuildRights right, byte bit)
    {
        var packet = new PcUpdateGuild(new GuildInfo(GuildId, "", "", CharacterId, [new GuildGroup(GroupId, "", right)], []));

        // The group's rights end it, before the empty list of members.
        Assert.Equal(bit, Encoded.Bytes(packet.Write)[^(sizeof(uint) + 1)]);
    }

    [Fact]
    public void AGuildWithAMemberInNoneOfItsGroupsIsNeitherBuiltNorRead()
    {
        Assert.Throws<ArgumentException>(() => new GuildInfo(GuildId, "Sao", "", CharacterId, [Members], [Master]));

        // The last member's group, the four bytes after its id, changed to one the guild has not.
        byte[] body = [.. Encoded.UInt32(0x227F050B), .. GuildBytes];
        var lastGroup = body.Length - sizeof(uint) - Encoded.Utf16("Kimi").Length - sizeof(uint);
        body[lastGroup]++;

        var read = PcUpdateGuild.TryRead(body);

        Assert.Equal(PacketError.UnexpectedValue, read.Error);
        Assert.Null(read.Packet);
    }

    [Fact]
    public void AGuildEqualsAnotherOnlyWithTheSameGroupsAndMembersInTheSameOrder()
    {
        var same = new GuildInfo(GuildId, "Sao", "Chào", CharacterId, [Masters, Members], [Master, Member]);

        Assert.Equal(Guild, same);
        Assert.Equal(Guild.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(Guild, new GuildInfo(GuildId, "Sao", "Chào", CharacterId, [Members, Masters], [Master, Member]));
        Assert.NotEqual(Guild, new GuildInfo(GuildId, "Sao", "Chào", CharacterId, [Masters, Members], [Member, Master]));
        Assert.NotEqual(Guild, new GuildInfo(GuildId, "Sao", "Khác", CharacterId, [Masters, Members], [Master, Member]));
    }

    [Fact]
    public void ALeavingWithNoMessageOnTheClientCannotBeWritten()
    {
        Assert.Throws<InvalidOperationException>(() => Encoded.Bytes(new PrQuitGuild((QuitGuildResult)5, CharacterId).Write));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    public void ARequestOfTheWrongLengthIsRefused(int cut)
    {
        byte[] answer = [.. Encoded.UInt32(0x2E7D05EE), .. Encoded.UInt32(GuildId), 1];

        Assert.Equal(PacketError.Truncated, PaInvitingGuild.TryRead(answer.AsSpan(0, answer.Length - cut)).Error);
        Assert.Equal(PacketError.TrailingBytes, PaInvitingGuild.TryRead([.. answer, 0]).Error);
        Assert.Equal(PacketError.UnexpectedValue, PaInvitingGuild.TryRead([.. answer[..^1], 2]).Error);
    }

    private delegate PacketReadResult<T> Decode<T>(ReadOnlySpan<byte> body) where T : class;

    private static void Check<T>(T packet, byte[] expected, Decode<T> read) where T : class, IPacket
    {
        Assert.Equal(expected, Encoded.Bytes(packet.Write));
        Assert.Equal(packet, read(expected).Packet);
    }
}

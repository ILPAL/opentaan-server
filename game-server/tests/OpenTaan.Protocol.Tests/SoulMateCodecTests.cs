using OpenTaan.Protocol;
using OpenTaan.Protocol.SoulMates;

namespace OpenTaan.Tests.Protocol;

public sealed class SoulMateCodecTests
{
    private const uint MateId = 0x10203040;
    private const uint RequesterId = 0x11223344;
    private const string Name = "Rồng";

    private static readonly SoulMateInfo Mate = new(MateId, 0x0506, Name, 0x0708090A, 0x11121314, 0x21222324, "Stage");
    private static readonly byte[] MateBytes =
    [
        .. Encoded.UInt32(MateId), .. Encoded.UInt16(0x0506), .. Encoded.Utf16(Name), .. Encoded.UInt32(0x0708090A),
        .. Encoded.UInt32(0x11121314), .. Encoded.UInt32(0x21222324), .. Encoded.Utf16("Stage"),
    ];

    [Fact]
    public void InvitationPacketNamesAndIdsFollowEachPacketsOwnOrder()
    {
        Check(new PqSoulMateAddSoulMate(Name),
            [.. Encoded.UInt32(0x6106087D), .. Encoded.Utf16(Name)], PqSoulMateAddSoulMate.TryRead);
        Check(new PrSoulMateAddSoulMate(3, Name),
            [.. Encoded.UInt32(0x611B087E), 3, .. Encoded.Utf16(Name)], PrSoulMateAddSoulMate.TryRead);
        Check(new PcSoulMateRequestedAddSoulMate(RequesterId, Name),
            [.. Encoded.UInt32(0xC0D00C21), .. Encoded.UInt32(RequesterId), .. Encoded.Utf16(Name)], PcSoulMateRequestedAddSoulMate.TryRead);
        Check(new PrSoulMateRequestedAddSoulMate(Name, RequesterId, true),
            [.. Encoded.UInt32(0xC2920C30), .. Encoded.Utf16(Name), .. Encoded.UInt32(RequesterId), 1], PrSoulMateRequestedAddSoulMate.TryRead);
        Check(new PcSoulMateResultAddSoulMate(Name, 4),
            [.. Encoded.UInt32(0x9D190AEE), .. Encoded.Utf16(Name), 4], PcSoulMateResultAddSoulMate.TryRead);
    }

    [Fact]
    public void SoulMateListCarriesInlineMatesTypedAppearancesAndTwoStatusSections()
    {
        var packet = new PcSoulMateAddSoulMate([Mate], [CharacterSamples.Appearance], [MateId], ["Lobby"]);
        byte[] statusSection = [.. Encoded.UInt32(1), .. Encoded.Utf16("Lobby")];
        byte[] body =
        [
            .. Encoded.UInt32(0x5FE0086F), .. Encoded.UInt32(1), .. MateBytes,
            .. Encoded.UInt32(1), .. CharacterSamples.AppearanceBytes,
            .. Encoded.UInt32(1), .. Encoded.UInt32(MateId), .. statusSection, .. statusSection,
        ];

        Assert.Equal(body, Encoded.Bytes(packet.Write));
        var read = PcSoulMateAddSoulMate.TryRead(body).Packet!;
        Assert.Equal(Mate, Assert.Single(read.MateInfos));
        Assert.Equal(CharacterSamples.Appearance, Assert.Single(read.Appearances));
        Assert.Equal(MateId, Assert.Single(read.OnlineMateIds));
        Assert.Equal("Lobby", Assert.Single(read.OnlineStatusTexts));

        body[^2] = (byte)'x';
        Assert.Equal(PacketError.UnexpectedValue, PcSoulMateAddSoulMate.TryRead(body).Error);
        Assert.Throws<InvalidOperationException>(() => Encoded.Bytes((packet with { Appearances = [] }).Write));
    }

    [Fact]
    public void RelationshipDatesUseUtcDaysAndFourSecondTicks()
    {
        Assert.Equal(0x00010001u, SoulMateInfo.PackStartDate(new DateTimeOffset(1900, 1, 2, 7, 0, 7, TimeSpan.FromHours(7))));
        Assert.Equal(0x545FFFFFu, SoulMateInfo.PackStartDate(new DateTimeOffset(2200, 1, 1, 23, 59, 59, TimeSpan.Zero)));
    }

    [Fact]
    public void DeletionAndUpdatesKeepCharacterIdsAndPointBalancesDistinct()
    {
        Check(new PqSoulMateDelSoulMate(MateId),
            [.. Encoded.UInt32(0x61790889), .. Encoded.UInt32(MateId)], PqSoulMateDelSoulMate.TryRead);
        Check(new PcSoulMateDelSoulMate(RequesterId, MateId, 1),
            [.. Encoded.UInt32(0x6053087B), .. Encoded.UInt32(RequesterId), .. Encoded.UInt32(MateId), 1], PcSoulMateDelSoulMate.TryRead);
        Check(new PcSoulMateTellLogInOut(MateId, "Lobby", "Unused", true),
            [.. Encoded.UInt32(0x695408DE), .. Encoded.UInt32(MateId), .. Encoded.Utf16("Lobby"), .. Encoded.Utf16("Unused"), 1],
            PcSoulMateTellLogInOut.TryRead);
        Check(new PcSoulMateUpdateMateInfo(Mate, "Lobby", 2),
            [.. Encoded.UInt32(0x7CED09B2), .. MateBytes, .. Encoded.Utf16("Lobby"), 2], PcSoulMateUpdateMateInfo.TryRead);
        Check(new PcSoulMateUpdateSoulPoint(RequesterId, 0x51525354),
            [.. Encoded.UInt32(0x88180A4C), .. Encoded.UInt32(RequesterId), .. Encoded.UInt32(0x51525354)], PcSoulMateUpdateSoulPoint.TryRead);
    }

    [Fact]
    public void BonusSettingsPreserveTheRequestButConfirmationUsesASafeSlot()
    {
        var request = new PcSoulMateUpdateBonusSetting(0, true, false, 0x11223344, 1);
        Check(request, [.. Encoded.UInt32(0xA9130B84), 0, 1, 0, .. Encoded.UInt32(0x11223344), 1], PcSoulMateUpdateBonusSetting.TryRead);
        Check(PcSoulMateUpdateBonusSetting.ForSlot(1, false, true),
            [.. Encoded.UInt32(0xA9130B84), 1, 0, 1, .. Encoded.UInt32(uint.MaxValue), 0], PcSoulMateUpdateBonusSetting.TryRead);
        Assert.Throws<ArgumentOutOfRangeException>(() => PcSoulMateUpdateBonusSetting.ForSlot(2, true, true));
    }

    private delegate PacketReadResult<T> Decode<T>(ReadOnlySpan<byte> body) where T : class;

    private static void Check<T>(T packet, byte[] expected, Decode<T> read) where T : class, IPacket
    {
        Assert.Equal(expected, Encoded.Bytes(packet.Write));
        Assert.Equal(packet, read(expected).Packet);
    }
}

using OpenTaan.Protocol;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Data;

namespace OpenTaan.Tests.Protocol;

/// <summary>
/// A character's bingo cards: listing and adding them, filling a cell, claiming the reward
/// and throwing a card away. Every value here is invented, each field's bytes unlike its
/// neighbours', and every expected body is written out by hand from the client's layout.
/// </summary>
public sealed class BingoCodecTests
{
    private static readonly BingoCard Card = new(0x01020304, 0x05060708);

    private static readonly BingoRewardDef Reward = new(
        BingoRewardKind.Gold, 0x11121314, 0x15161718, 0x191A1B1C, 0x1D1E1F20, 0x21222324, 0x25262728, 0x292A, new GameDateTime(0x2B2C2D2E));

    private static readonly BingoCardDetail Detail = new(0x01020304, Reward,
    [
        new BingoCell(0x3132333435363738, 0x01, 0x393A3B3C, 0x3D3E3F40, 0x41, 0x42, IsFilled: false),
        new BingoCell(0x5152535455565758, 0x02, 0x595A5B5C, 0x5D5E5F60, 0x61, 0x62, IsFilled: true),
    ]);

    [Fact]
    public void AFillIsTheSlotTheCardTheCellThenTheMaterialAndWhereItIs()
    {
        var fill = new PqFillBingoCell(0x01, 0x02030405, 0x060708090A0B0C0D, 0x0E, 0x0F10111213141516, 0x1718191A, 0x1B1C1D1E);
        byte[] expected =
        [
            .. Encoded.UInt32(PqFillBingoCell.RegistryId),
            0x01, .. Encoded.UInt32(0x02030405),
            .. Encoded.UInt64(0x060708090A0B0C0D), 0x0E,
            .. Encoded.UInt64(0x0F10111213141516), .. Encoded.UInt32(0x1718191A), .. Encoded.UInt32(0x1B1C1D1E),
        ];

        Assert.Equal(expected, Encoded.Bytes(fill.Write));
        Assert.Equal(fill, PqFillBingoCell.TryRead(expected).Packet);
    }

    [Fact]
    public void AClaimIsTheSlotAndTheCard()
    {
        var claim = new PqRewardBingoCard(0x01, 0x02030405);
        byte[] expected = [.. Encoded.UInt32(PqRewardBingoCard.RegistryId), 0x01, .. Encoded.UInt32(0x02030405)];

        Assert.Equal(expected, Encoded.Bytes(claim.Write));
        Assert.Equal(claim, PqRewardBingoCard.TryRead(expected).Packet);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void ADeleteSaysWhetherTheClientSendsItAfterAReward(bool afterReward, byte flag)
    {
        var delete = new PqDeleteBingoCard(0x01, 0x02030405, afterReward);
        byte[] expected = [.. Encoded.UInt32(PqDeleteBingoCard.RegistryId), 0x01, .. Encoded.UInt32(0x02030405), flag];

        Assert.Equal(expected, Encoded.Bytes(delete.Write));
        Assert.Equal(delete, PqDeleteBingoCard.TryRead(expected).Packet);
        Assert.Equal(PacketError.UnexpectedValue, PqDeleteBingoCard.TryRead([.. expected[..^1], 2]).Error);
    }

    [Fact]
    public void AFillIsAnsweredWithThePositionFilledAndTheWholeCard()
    {
        var answer = new PrFillBingoCell(0x01, 0x02, Detail);
        byte[] expected = [.. Encoded.UInt32(PrFillBingoCell.RegistryId), 0x01, 0, 0x02, .. DetailBytes()];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        var read = PrFillBingoCell.TryRead(expected).Packet!;
        Assert.Equal((0x01, 0x02), (read.CharacterSlot, read.Position));
        AssertIsDetail(read.Card!);
    }

    [Fact]
    public void ARefusedFillIsAnsweredWithoutACard()
    {
        var answer = new PrFillBingoCell(0x01, 0x02, Card: null);
        byte[] expected = [.. Encoded.UInt32(PrFillBingoCell.RegistryId), 0x01, 1, 0x02];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, PrFillBingoCell.TryRead(expected).Packet);
    }

    [Fact]
    public void AClaimIsAnsweredWithTheCardAndItsReward()
    {
        var answer = new PrRewardBingoCard(0x01, 0x02030405, Reward);
        byte[] expected = [.. Encoded.UInt32(PrRewardBingoCard.RegistryId), 0x01, 0, .. Encoded.UInt32(0x02030405), .. RewardBytes()];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, PrRewardBingoCard.TryRead(expected).Packet);
    }

    [Fact]
    public void ARefusedClaimIsAnsweredWithTheCardAlone()
    {
        var answer = new PrRewardBingoCard(0x01, 0x02030405, Reward: null);
        byte[] expected = [.. Encoded.UInt32(PrRewardBingoCard.RegistryId), 0x01, 1, .. Encoded.UInt32(0x02030405)];

        Assert.Equal(expected, Encoded.Bytes(answer.Write));
        Assert.Equal(answer, PrRewardBingoCard.TryRead(expected).Packet);
    }

    [Fact]
    public void ADeleteIsAnsweredWithTheCardUnlessItIsRefused()
    {
        var deleted = new PrDeleteBingoCard(0x01, 0x02030405);
        var refused = new PrDeleteBingoCard(0x01, CardId: null);
        byte[] expectedDeleted = [.. Encoded.UInt32(PrDeleteBingoCard.RegistryId), 0x01, 0, .. Encoded.UInt32(0x02030405)];
        byte[] expectedRefused = [.. Encoded.UInt32(PrDeleteBingoCard.RegistryId), 0x01, 1];

        Assert.Equal(expectedDeleted, Encoded.Bytes(deleted.Write));
        Assert.Equal(expectedRefused, Encoded.Bytes(refused.Write));
        Assert.Equal(deleted, PrDeleteBingoCard.TryRead(expectedDeleted).Packet);
        Assert.Equal(refused, PrDeleteBingoCard.TryRead(expectedRefused).Packet);
    }

    [Fact]
    public void AnAddedCardIsTheCardAndThenItsDetail()
    {
        var added = new PcAddBingoCard(0x01, Card, Detail);
        byte[] expected = [.. Encoded.UInt32(PcAddBingoCard.RegistryId), 0x01, .. CardBytes(), .. DetailBytes()];

        Assert.Equal(expected, Encoded.Bytes(added.Write));
        var read = PcAddBingoCard.TryRead(expected).Packet!;
        Assert.Equal((0x01, Card), (read.CharacterSlot, read.Card));
        AssertIsDetail(read.Detail);
    }

    [Fact]
    public void TheListIsTheCardsAndThenTheirDetailsInAnEnvelope()
    {
        var list = new PcSetBingoCardList(0x01, [Card, new BingoCard(0x71727374, 0x75767778)], [Detail]);
        byte[] contents = [.. Encoded.UInt32(1), .. DetailBytes()];
        byte[] envelope = [(byte)'S', 0, .. Encoded.UInt32(ZeroStartAdler32.Of(contents)), .. contents];
        byte[] expected =
        [
            .. Encoded.UInt32(PcSetBingoCardList.RegistryId), 0x01,
            .. Encoded.UInt32(2), .. CardBytes(), .. Encoded.UInt32(BingoCard.RegistryId), .. Encoded.UInt32(0x71727374), .. Encoded.UInt32(0x75767778),
            .. Encoded.UInt32((uint)envelope.Length), .. envelope,
        ];

        Assert.Equal(expected, Encoded.Bytes(list.Write));
        var read = PcSetBingoCardList.TryRead(expected).Packet!;
        Assert.Equal(list.Cards, read.Cards);
        AssertIsDetail(Assert.Single(read.Details));
    }

    [Fact]
    public void AListWithNoCardsIsAList()
    {
        var body = Encoded.Bytes(new PcSetBingoCardList(0x01, [], []).Write);

        var read = PcSetBingoCardList.TryRead(body).Packet!;

        Assert.Empty(read.Cards);
        Assert.Empty(read.Details);
    }

    [Fact]
    public void AListWhoseEnvelopeIsDamagedOrHoldsMoreIsRefused()
    {
        var body = Encoded.Bytes(new PcSetBingoCardList(0x01, [], [Detail]).Write);
        body[^1] ^= 0xFF;
        Assert.Equal(PacketError.UnexpectedValue, PcSetBingoCardList.TryRead(body).Error);

        var envelope = DataEnvelope.Wrap([.. Encoded.UInt32(0), 0x00]);
        byte[] more = [.. Encoded.UInt32(PcSetBingoCardList.RegistryId), 0x01, .. Encoded.UInt32(0), .. Encoded.UInt32((uint)envelope.Length), .. envelope];
        Assert.Equal(PacketError.TrailingBytes, PcSetBingoCardList.TryRead(more).Error);
    }

    [Fact]
    public void ADetailWhoseRewardIsAnotherObjectIsRefused()
    {
        byte[] body = [.. Encoded.UInt32(PrFillBingoCell.RegistryId), 0x01, 0, 0x02, .. DetailBytes()];
        Encoded.UInt32(BingoCell.RegistryId).CopyTo(body, sizeof(uint) + 3 + sizeof(uint) + sizeof(uint));

        Assert.Equal(PacketError.WrongRegistryId, PrFillBingoCell.TryRead(body).Error);
    }

    [Fact]
    public void ABodyCutShortOrWithBytesLeftOverIsRefused()
    {
        (byte[] Body, Func<byte[], PacketError> Read)[] packets =
        [
            (Encoded.Bytes(new PqFillBingoCell(1, 2, 3, 4, 5, 6, 7).Write), body => PqFillBingoCell.TryRead(body).Error),
            (Encoded.Bytes(new PqRewardBingoCard(1, 2).Write), body => PqRewardBingoCard.TryRead(body).Error),
            (Encoded.Bytes(new PqDeleteBingoCard(1, 2, true).Write), body => PqDeleteBingoCard.TryRead(body).Error),
            (Encoded.Bytes(new PrFillBingoCell(1, 2, null).Write), body => PrFillBingoCell.TryRead(body).Error),
            (Encoded.Bytes(new PrFillBingoCell(1, 2, Detail).Write), body => PrFillBingoCell.TryRead(body).Error),
            (Encoded.Bytes(new PrRewardBingoCard(1, 2, Reward).Write), body => PrRewardBingoCard.TryRead(body).Error),
            (Encoded.Bytes(new PrDeleteBingoCard(1, 2).Write), body => PrDeleteBingoCard.TryRead(body).Error),
            (Encoded.Bytes(new PcAddBingoCard(1, Card, Detail).Write), body => PcAddBingoCard.TryRead(body).Error),
            (Encoded.Bytes(new PcSetBingoCardList(1, [Card], [Detail]).Write), body => PcSetBingoCardList.TryRead(body).Error),
        ];

        foreach (var (body, read) in packets)
        {
            Assert.Equal(PacketError.None, read(body));
            Assert.All(Enumerable.Range(0, body.Length), length => Assert.NotEqual(PacketError.None, read(body[..length])));
            Assert.Equal(PacketError.TrailingBytes, read([.. body, 0x00]));
        }
    }

    [Fact]
    public void TheRewardKindsAreTheClientsNumbers()
    {
        Assert.Equal([(BingoRewardKind)1, (BingoRewardKind)2, (BingoRewardKind)3], [BingoRewardKind.Item, BingoRewardKind.Gold, BingoRewardKind.Experience]);
    }

    private static void AssertIsDetail(BingoCardDetail read)
    {
        Assert.Equal((Detail.CardId, Detail.Reward), (read.CardId, read.Reward));
        Assert.Equal(Detail.Cells, read.Cells);
    }

    private static byte[] CardBytes() =>
        [.. Encoded.UInt32(BingoCard.RegistryId), .. Encoded.UInt32(0x01020304), .. Encoded.UInt32(0x05060708)];

    private static byte[] RewardBytes() =>
    [
        .. Encoded.UInt32(BingoRewardDef.RegistryId), 2, .. Encoded.UInt32(0x11121314), .. Encoded.UInt32(0x15161718), .. Encoded.UInt32(0x191A1B1C),
        .. Encoded.UInt32(0x1D1E1F20), .. Encoded.UInt32(0x21222324), .. Encoded.UInt32(0x25262728), .. Encoded.UInt16(0x292A), .. Encoded.UInt32(0x2B2C2D2E),
    ];

    private static byte[] DetailBytes() =>
    [
        .. Encoded.UInt32(BingoCardDetail.RegistryId), .. Encoded.UInt32(0x01020304), .. RewardBytes(),
        .. Encoded.UInt32(2),
        .. Encoded.UInt32(BingoCell.RegistryId), .. Encoded.UInt64(0x3132333435363738), 0x01, .. Encoded.UInt32(0x393A3B3C), .. Encoded.UInt32(0x3D3E3F40), 0x41, 0x42, 0,
        .. Encoded.UInt32(BingoCell.RegistryId), .. Encoded.UInt64(0x5152535455565758), 0x02, .. Encoded.UInt32(0x595A5B5C), .. Encoded.UInt32(0x5D5E5F60), 0x61, 0x62, 1,
    ];
}

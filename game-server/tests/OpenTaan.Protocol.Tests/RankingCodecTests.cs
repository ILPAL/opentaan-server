using OpenTaan.Protocol;
using OpenTaan.Protocol.Rankings;

namespace OpenTaan.Tests.Protocol;

public sealed class RankingCodecTests
{
    private const uint CharacterId = 0x21222324;
    private const string Name = "Rồng";

    private static readonly UserRank Row = new(0x01020304, Name, -0x05060708, CharacterId, 0x11121314, 0x15161718);

    private static readonly byte[] RowBytes =
    [
        .. Encoded.UInt32(0x0E17032B), .. Encoded.Int32(0x01020304), .. Encoded.Utf16(Name), .. Encoded.Int32(-0x05060708),
        .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(0x11121314), .. Encoded.UInt32(0x15161718),
    ];

    [Fact]
    public void OpeningTheRankingAsksForItsPagesAndTheCharactersOwnPlace()
    {
        Check(new PqRankingTotal(RankingKind.Teams), [.. Encoded.UInt32(0x28CD058F), .. Encoded.UInt32(1)], PqRankingTotal.TryRead);
        Check(new PrRankingTotal(RankingKind.Teams, 0x31323334),
            [.. Encoded.UInt32(0x28DA0590), .. Encoded.UInt32(1), .. Encoded.UInt32(0x31323334)], PrRankingTotal.TryRead);
        Check(new PqGetUserRank(CharacterId), [.. Encoded.UInt32(0x2286050C), .. Encoded.UInt32(CharacterId)], PqGetUserRank.TryRead);
        Check(new PrGetUserRank(0x41424344, Row, 0x45464748),
            [.. Encoded.UInt32(0x2292050D), .. Encoded.UInt32(0x41424344), .. RowBytes, .. Encoded.UInt32(0x45464748)], PrGetUserRank.TryRead);
    }

    [Fact]
    public void APageCarriesItsNumberThenItsRows()
    {
        var second = Row with { Place = 2, PlacesGained = 0 };
        byte[] secondBytes =
        [
            .. Encoded.UInt32(0x0E17032B), .. Encoded.Int32(2), .. Encoded.Utf16(Name), .. Encoded.Int32(0),
            .. Encoded.UInt32(CharacterId), .. Encoded.UInt32(0x11121314), .. Encoded.UInt32(0x15161718),
        ];

        Check(new PqGetUserRanking(0x31323334), [.. Encoded.UInt32(0x3428064A), .. Encoded.UInt32(0x31323334)], PqGetUserRanking.TryRead);
        Check(new PrGetUserRanking(0x31323334, [Row, second]),
            [.. Encoded.UInt32(0x3437064B), .. Encoded.UInt32(0x31323334), .. Encoded.UInt32(2), .. RowBytes, .. secondBytes], PrGetUserRanking.TryRead);
        Check(new PrGetUserRanking(0, []), [.. Encoded.UInt32(0x3437064B), .. Encoded.UInt32(0), .. Encoded.UInt32(0)], PrGetUserRanking.TryRead);
    }

    [Fact]
    public void TheLastPageIsAskedForWithEveryBitSet()
    {
        byte[] body = [.. Encoded.UInt32(0x3428064A), 0xFF, 0xFF, 0xFF, 0xFF];

        Assert.Equal(new PqGetUserRanking(PqGetUserRanking.LastPage), PqGetUserRanking.TryRead(body).Packet);
    }

    [Fact]
    public void ACharacterWithNoPlaceHasEveryBitOfItSet()
    {
        var answer = new PrGetUserRank(0, Row with { Place = UserRank.NotRanked }, 0);

        // The place follows the packet's id, its first field and the row's id.
        Assert.Equal([0xFF, 0xFF, 0xFF, 0xFF], Encoded.Bytes(answer.Write)[12..16]);
    }

    [Fact]
    public void APageOfMoreRowsThanTheClientHasRoomForIsNeitherBuiltNorRead()
    {
        UserRank[] full = [.. Enumerable.Repeat(Row, 10)];
        byte[] Body(int rows) =>
            [.. Encoded.UInt32(0x3437064B), .. Encoded.UInt32(0), .. Encoded.UInt32((uint)rows), .. Enumerable.Repeat(RowBytes, rows).SelectMany(row => row)];

        Check(new PrGetUserRanking(0, full), Body(10), PrGetUserRanking.TryRead);

        Assert.Throws<ArgumentException>(() => new PrGetUserRanking(0, [.. full, Row]));
        Assert.Equal(PacketError.UnexpectedValue, PrGetUserRanking.TryRead(Body(11)).Error);
    }

    [Fact]
    public void APageEqualsAnotherOnlyWithTheSameRowsInTheSameOrder()
    {
        var second = Row with { Place = 2 };
        var page = new PrGetUserRanking(1, [Row, second]);
        var same = new PrGetUserRanking(1, [Row, second]);

        Assert.Equal(page, same);
        Assert.Equal(page.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(page, new PrGetUserRanking(1, [second, Row]));
        Assert.NotEqual(page, new PrGetUserRanking(2, [Row, second]));
    }

    [Theory]
    [InlineData(RankingSearchBy.CharacterName, 0)]
    [InlineData(RankingSearchBy.CharacterPlace, 1)]
    [InlineData(RankingSearchBy.TeamName, 2)]
    [InlineData(RankingSearchBy.TeamPlace, 3)]
    public void ASearchSaysWhatItIsByThenThePlaceThenTheName(RankingSearchBy by, byte value)
    {
        Check(new PqUserRankingSearch(by, 0x31323334, Name),
            [.. Encoded.UInt32(0x4A610780), value, .. Encoded.UInt32(0x31323334), .. Encoded.Utf16(Name)], PqUserRankingSearch.TryRead);
    }

    [Theory]
    [InlineData(RankingSearchResult.Found, 0)]
    [InlineData(RankingSearchResult.NoSuchPlace, 1)]
    [InlineData(RankingSearchResult.NotFound, 2)]
    public void EachSearchIsAnsweredWithAResultAndARow(RankingSearchResult result, byte value)
    {
        Check(new PrUserRankingSearch(result, 0x09), [.. Encoded.UInt32(0x4A730781), value, 0x09], PrUserRankingSearch.TryRead);
        Check(new PrTeamRankingSearch(result, 0x09), [.. Encoded.UInt32(0x49000769), value, 0x09], PrTeamRankingSearch.TryRead);
    }

    [Fact]
    public void ASearchResultTheClientIgnoresCannotBeWritten()
    {
        Assert.Throws<InvalidOperationException>(() => Encoded.Bytes(new PrUserRankingSearch((RankingSearchResult)3, 0).Write));
        Assert.Throws<InvalidOperationException>(() => Encoded.Bytes(new PrTeamRankingSearch((RankingSearchResult)3, 0).Write));
    }

    [Fact]
    public void ARankedCharacterIsShownWithEachObjectBehindAFlagThenItsTeam()
    {
        Check(new PqRankUserInfo(CharacterId), [.. Encoded.UInt32(0x283D0578), .. Encoded.UInt32(CharacterId)], PqRankUserInfo.TryRead);
        Check(new PrRankUserInfo(CharacterSamples.Character, CharacterSamples.Appearance, Name, 0x31323334),
            [
                .. Encoded.UInt32(0x284A0579), 1, .. CharacterSamples.CharacterBytes, 1, .. CharacterSamples.AppearanceBytes,
                .. Encoded.Utf16(Name), .. Encoded.UInt32(0x31323334),
            ],
            PrRankUserInfo.TryRead);
        Check(PrRankUserInfo.NotFound,
            [.. Encoded.UInt32(0x284A0579), 0, 0, .. Encoded.Utf16(string.Empty), .. Encoded.UInt32(0)], PrRankUserInfo.TryRead);
    }

    [Fact]
    public void ARequestOfTheWrongLengthIsRefused()
    {
        byte[] search = [.. Encoded.UInt32(0x4A610780), 0, .. Encoded.UInt32(0), .. Encoded.Utf16(Name)];

        Refuses(search, PqUserRankingSearch.TryRead, PacketError.CountOutOfRange);
        Refuses([.. Encoded.UInt32(0x28CD058F), .. Encoded.UInt32(0)], PqRankingTotal.TryRead);
        Refuses([.. Encoded.UInt32(0x2286050C), .. Encoded.UInt32(0)], PqGetUserRank.TryRead);
        Refuses([.. Encoded.UInt32(0x3428064A), .. Encoded.UInt32(0)], PqGetUserRanking.TryRead);
        Refuses([.. Encoded.UInt32(0x283D0578), .. Encoded.UInt32(0)], PqRankUserInfo.TryRead);
    }

    private delegate PacketReadResult<T> Decode<T>(ReadOnlySpan<byte> body) where T : class;

    private static void Check<T>(T packet, byte[] expected, Decode<T> read) where T : class, IPacket
    {
        Assert.Equal(expected, Encoded.Bytes(packet.Write));
        Assert.Equal(packet, read(expected).Packet);
    }

    // A body one byte short is refused as cutShort says, and one a byte long for that byte.
    private static void Refuses<T>(byte[] body, Decode<T> read, PacketError cutShort = PacketError.Truncated) where T : class
    {
        Assert.Equal(PacketError.None, read(body).Error);
        Assert.Equal(cutShort, read(body.AsSpan(0, body.Length - 1)).Error);
        Assert.Equal(PacketError.TrailingBytes, read([.. body, 0]).Error);
    }
}

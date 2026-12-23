namespace OpenTaan.Protocol.Bingo;

/// <summary>What is on a bingo card a character owns: the reward it gives, and its cells as they are now.</summary>
/// <remarks>
/// <para>
/// The client shows the reward of this detail once the card is complete, before the player
/// asks for it, and never the one the answer to a claim carries. So a card's reward has to
/// be drawn before the card is first sent.
/// </para>
/// <para>
/// The client draws the cells in the order they are sent, and draws as many as the card's
/// size in its own table asks for, so all of them are sent, in the order of their positions.
/// </para>
/// </remarks>
/// <param name="CardId">The card's <see cref="BingoCard.CardId"/>.</param>
/// <param name="Reward">What it gives once it is complete.</param>
/// <param name="Cells">All of its cells, in the order of their positions.</param>
[WireClass("BingoCardDetail")]
public sealed record BingoCardDetail(uint CardId, BingoRewardDef Reward, IReadOnlyList<BingoCell> Cells)
{
    /// <summary>The fewest bytes one can occupy: with no cells.</summary>
    internal const int MinimumSize = (3 * sizeof(uint)) + BingoRewardDef.Size;

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<BingoCardDetail>.RegistryId;

    internal static BingoCardDetail ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        return new BingoCardDetail(
            reader.ReadUInt32(),
            BingoRewardDef.ReadFrom(ref reader),
            reader.ReadList(BingoCell.Size, BingoCell.ReadFrom));
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(CardId);
        Reward.WriteTo(writer);
        writer.WriteList(Cells, static (list, cell) => cell.WriteTo(list));
    }
}

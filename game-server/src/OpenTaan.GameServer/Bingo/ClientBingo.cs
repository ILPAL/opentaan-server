using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Bingo;
using BingoRewardDef = OpenTaan.Protocol.Bingo.BingoRewardDef;

namespace OpenTaan.GameServer.Bingo;

/// <summary>A character's bingo cards as the client is sent them.</summary>
internal static class ClientBingo
{
    /// <summary>Which card <paramref name="card"/> is.</summary>
    public static BingoCard CardOf(StoredBingoCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return new BingoCard(card.CardId, card.CardDefId);
    }

    /// <summary>What is on <paramref name="card"/>, whose cells <paramref name="definition"/> gives, in the order of their positions.</summary>
    /// <remarks>
    /// A free cell is sent full, as nothing fills it: the client counts a line by which of its
    /// cells are full, whatever their kind.
    /// </remarks>
    public static BingoCardDetail DetailOf(StoredBingoCard card, BingoCardDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(definition);

        return new BingoCardDetail(
            card.CardId,
            RewardOf(card.Reward),
            [.. definition.Cells.Select(cell =>
            {
                // The client counts positions from 1, and its table from 0.
                var position = (byte)(cell.Position + 1);
                return new BingoCell(
                    UidOf(card.CardId, position),
                    position,
                    cell.ObjectiveId,
                    cell.MaterialItemId,
                    cell.Required,
                    Progress: 0,
                    IsFilled: cell.Kind == BingoCellKind.Free);
            })]);
    }

    // A cell's id, which no other cell of any card has: the card's, then the cell's position.
    private static ulong UidOf(uint cardId, byte position) => ((ulong)cardId << 8) | position;

    private static BingoRewardDef RewardOf(BingoRewardDefinition reward) => new(
        reward.Kind,
        reward.ItemIdOrAmount,
        reward.Weight,
        reward.Quantity,
        reward.Variant1,
        reward.Variant2,
        reward.Variant3,
        reward.Days ?? 0,
        reward.Expires is { } expires ? GameDateTime.FromDateTime(expires) : GameDateTime.Never);
}

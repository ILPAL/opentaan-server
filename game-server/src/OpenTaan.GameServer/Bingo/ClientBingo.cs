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
    /// cells are full, whatever their kind. It also tells whether a ring's cell is full by how
    /// many are in it, so a full cell is sent with all it takes.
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
                var isFull = BingoRules.IsFull(cell, card.FilledCells);
                return new BingoCell(
                    UidOf(card.CardId, position),
                    position,
                    cell.ObjectiveId,
                    cell.MaterialItemId,
                    cell.Required,
                    Progress: isFull ? cell.Required : (byte)0,
                    IsFilled: isFull);
            })]);
    }

    /// <summary>A cell's id, which no other cell of any card has: the card's, then the cell's position as the client counts it.</summary>
    public static ulong UidOf(uint cardId, byte position) => ((ulong)cardId << 8) | position;

    /// <summary>What a card gives.</summary>
    public static BingoRewardDef RewardOf(BingoRewardDefinition reward)
    {
        ArgumentNullException.ThrowIfNull(reward);
        return new BingoRewardDef(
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
}

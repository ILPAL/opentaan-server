using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Inventories;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.Bingo;

/// <summary>The rules of owning and playing a bingo card, which every store applies.</summary>
internal static class BingoRules
{
    /// <summary>The most bingo cards a character can have, as the client's message for one too many says.</summary>
    internal const int MostCards = 10;

    /// <summary>One of <paramref name="rewards"/>, each as likely as its weight is of all their weights together.</summary>
    /// <exception cref="ArgumentException">No reward has a weight, so none can be drawn.</exception>
    internal static BingoRewardDefinition Draw(IReadOnlyList<BingoRewardDefinition> rewards, Random random)
    {
        ArgumentNullException.ThrowIfNull(rewards);
        ArgumentNullException.ThrowIfNull(random);

        var weights = rewards.Sum(reward => (long)reward.Weight);
        if (weights == 0)
        {
            throw new ArgumentException("No reward has a weight.", nameof(rewards));
        }

        var drawn = random.NextInt64(weights);
        foreach (var reward in rewards)
        {
            if (drawn < reward.Weight)
            {
                return reward;
            }

            drawn -= reward.Weight;
        }

        throw new ArgumentOutOfRangeException(nameof(random), "It drew past the last reward.");
    }

    /// <summary>Whether <paramref name="cell"/> is full on a card whose owner filled <paramref name="filledCells"/>: a free cell always is.</summary>
    internal static bool IsFull(BingoCellDefinition cell, IReadOnlyList<byte> filledCells)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return cell.Kind == BingoCellKind.Free || filledCells.Contains(cell.Position);
    }

    /// <summary>
    /// Whether <paramref name="card"/> gives its reward to an owner who filled
    /// <paramref name="filledCells"/>: it has as many full lines as it takes, across, down or
    /// corner to corner, and every cell that takes a ring is full, in a line or not.
    /// </summary>
    /// <remarks>The client offers the reward by the same rule.</remarks>
    internal static bool IsComplete(BingoCardDefinition card, IReadOnlyList<byte> filledCells)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(filledCells);

        if (card.Cells.Any(cell => cell.Kind == BingoCellKind.Ring && !IsFull(cell, filledCells)))
        {
            return false;
        }

        var full = card.Cells.Where(cell => IsFull(cell, filledCells)).Select(cell => (int)cell.Position).ToHashSet();
        var size = card.GridSize;
        var along = Enumerable.Range(0, size).ToArray();
        var lines = along.Select(row => along.Select(column => (row * size) + column))
            .Concat(along.Select(column => along.Select(row => (row * size) + column)))
            .Append(along.Select(step => step * (size + 1)))
            .Append(along.Select(step => (step + 1) * (size - 1)));
        return lines.Count(line => line.All(full.Contains)) >= card.RequiredLines;
    }

    /// <summary>What filling <paramref name="cell"/> takes of <paramref name="material"/> among <paramref name="owned"/>, or null when there is not enough of it in one stack that has not expired.</summary>
    internal static ItemUse? Take(IReadOnlyList<StoredItem> owned, BingoMaterial material, BingoCellDefinition cell, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(cell);

        return owned
            .Where(item => material.Is(item) && item.Details.Quantity >= cell.Required && !InventoryRules.HasExpired(item.Details, now))
            .Select(item => (ItemUse?)new ItemUse(item, cell.Required))
            .FirstOrDefault();
    }

    /// <summary>What <paramref name="reward"/> makes of a character's gold and experience, or null when it gives an item.</summary>
    internal static CharacterProgress? Pay(CharacterProgress progress, BingoRewardDefinition reward)
    {
        ArgumentNullException.ThrowIfNull(reward);
        return reward.Kind switch
        {
            BingoRewardKind.Item => null,
            BingoRewardKind.Gold => progress.WithGold(reward.ItemIdOrAmount),
            BingoRewardKind.Experience => progress.WithExperience(reward.ItemIdOrAmount),
            _ => throw new ArgumentOutOfRangeException(nameof(reward), reward.Kind, "The client has no such reward."),
        };
    }
}

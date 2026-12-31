using OpenTaan.GameServer.Characters;
using OpenTaan.GameServer.Matches;

namespace OpenTaan.GameServer.Quests;

/// <summary>The quests the host offers and the clock that tells their days apart.</summary>
public sealed record QuestBook(QuestCatalog Catalog, ClientClock Clock);

/// <summary>A goal whose count changed, with its new count.</summary>
public readonly record struct GoalChange(uint QuestId, byte Goal, ushort Count);

/// <summary>What to tell the character of its quests after a payment.</summary>
/// <param name="Character">Its quests and level now, including any quests just given.</param>
/// <param name="LevelBefore">Its level before the payment, or its current level on a retry.</param>
/// <param name="Changed">The counts that changed, or null when a retry cannot tell which did.</param>
public sealed record QuestGains(CharacterQuests Character, ushort LevelBefore, IReadOnlyList<GoalChange>? Changed)
{
    internal static QuestGains Retry(ushort level, IReadOnlyList<StoredQuest> quests) =>
        new(new CharacterQuests(level, quests), level, null);
}

/// <summary>A payment to count towards quests, or to read back when its first answer was lost.</summary>
internal sealed record QuestPayment(MatchPayment Payment, QuestBook Book, DateTimeOffset Ended, ushort Level, ushort? LevelBefore, uint GuildPoints)
{
    internal uint CharacterId => Payment.CharacterId;

    internal IReadOnlyList<GoalChange> ChangesTo(IEnumerable<StoredQuest> quests) =>
        QuestRules.Advance(Book.Catalog, quests, Payment, GuildPoints);

    // Only a new payment has a level before it. Guilds are credited once for the whole match.
    internal static IEnumerable<QuestPayment> Of(MatchRecord match, bool newMatch,
        IReadOnlyDictionary<uint, CharacterProgress> kept, IReadOnlyDictionary<uint, ushort> paidFrom)
    {
        if (match.Quests is not { Catalog.Count: > 0 } book)
        {
            yield break;
        }

        foreach (var payment in match.Payments)
        {
            var id = payment.CharacterId;
            if (payment is { Ending: MatchEnding.Played, Deeds: not null } && kept.TryGetValue(id, out var progress))
            {
                yield return new QuestPayment(payment, book, match.Ended, progress.Level,
                    paidFrom.TryGetValue(id, out var before) ? before : null, newMatch ? progress.GuildPoints ?? 0 : 0);
            }
        }
    }
}

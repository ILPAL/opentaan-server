namespace OpenTaan.GameServer.Rankings;

/// <summary>A page of the ranking.</summary>
/// <param name="Page">Which page it is, from 0.</param>
/// <param name="Pages">How many pages there are. A ranking with no one in it has one, with no rows.</param>
/// <param name="Rows">The characters on it, by place.</param>
public sealed record RankingPage(uint Page, uint Pages, IReadOnlyList<RankedCharacter> Rows);

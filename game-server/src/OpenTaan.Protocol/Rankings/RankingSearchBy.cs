namespace OpenTaan.Protocol.Rankings;

/// <summary>What a search of a ranking goes by. The two for teams are chosen from the same list as the others.</summary>
public enum RankingSearchBy : byte
{
    CharacterName = 0,
    CharacterPlace = 1,
    TeamName = 2,
    TeamPlace = 3,
}

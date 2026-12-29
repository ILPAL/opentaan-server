using OpenTaan.GameServer.Characters;
using OpenTaan.Protocol.Rankings;

namespace OpenTaan.GameServer.Rankings;

/// <summary>A character as the last update of the ranking found it.</summary>
/// <param name="CharacterId">The character.</param>
/// <param name="Name">The name it has now.</param>
/// <param name="Place">Its place, from 1.</param>
/// <param name="PreviousPlace">The place it had before that update, or null when it was not ranked then.</param>
/// <param name="Experience">The experience it was ranked with.</param>
public sealed record RankedCharacter(uint CharacterId, string Name, int Place, int? PreviousPlace, uint Experience)
{
    /// <summary>The level it was ranked with, the one <see cref="Experience"/> reaches.</summary>
    public ushort Level => LevelTable.LevelOf(Experience);

    /// <summary>How many places it rose, negative when it fell, and 0 when it was not ranked before.</summary>
    public int PlacesGained => PreviousPlace is { } previous ? previous - Place : 0;

    /// <summary>The page it is on, from 0.</summary>
    public uint Page => PageOf(Place);

    // The page a place is on. A place left empty keeps its row, so a page can have fewer.
    internal static uint PageOf(int place) => (uint)(place - 1) / PrGetUserRanking.MostRows;
}

using OpenTaan.GameServer.Rooms;

namespace OpenTaan.GameServer.Matches;

/// <summary>Which character a match's next turn goes to: the teams take turns, and each team goes round its own characters, the least delayed first.</summary>
/// <remarks>
/// <para>
/// After a character of one team, the turn goes to the other team, so no team plays twice in
/// a row while the other has a character left. A team with no character in play is passed
/// over. Which team a character is on is where its slot is drawn; see <see cref="Seating.TeamOf"/>.
/// </para>
/// <para>
/// A team goes round its characters: each has one turn before any has another, so nobody is
/// kept waiting by a teammate that plays fast. Within a round, the turn goes to the character
/// whose turns have taken the least so far, and of several to the one in the lowest slot. So
/// two against two, seated in slots 0 and 1 against 2 and 3, play 0, 2, 1, 3 at first, and
/// if 0 took longer than 1, then 1, 2 or 3, and 0.
/// </para>
/// <para>
/// Where no delays are given, as in a mission, each round goes in slot order.
/// </para>
/// </remarks>
public sealed class TurnOrder
{
    // Every character that has had a turn in the round its team is in.
    private readonly HashSet<byte> _played = [];
    private readonly Dictionary<byte, ulong> _delays = [];

    /// <summary>Records that the character in <paramref name="slot"/> has the turn, which starts its team's next round if it has had one in this.</summary>
    public void Played(byte slot)
    {
        if (!_played.Add(slot))
        {
            _played.RemoveWhere(other => Seating.TeamOf(other) == Seating.TeamOf(slot));
            _played.Add(slot);
        }
    }

    /// <summary>Records that the turn the character in <paramref name="slot"/> has just had took <paramref name="delay"/>.</summary>
    public void Delayed(byte slot, uint delay) => _delays[slot] = DelayOf(slot) + delay;

    /// <summary>
    /// The slot of the character whose turn comes after the turn of the one in
    /// <paramref name="slot"/>, among the characters in <paramref name="inPlay"/>; null when
    /// none is in play. The character in <paramref name="slot"/> plays again only when no
    /// other is in play.
    /// </summary>
    public byte? After(byte slot, IReadOnlyCollection<byte> inPlay)
    {
        ArgumentNullException.ThrowIfNull(inPlay);

        var team = Seating.TeamOf(slot);
        return NextOf(inPlay.Where(other => Seating.TeamOf(other) != team))
            ?? NextOf(inPlay.Where(other => Seating.TeamOf(other) == team && other != slot))
            ?? (inPlay.Contains(slot) ? slot : null);
    }

    // The next of a team's characters: the least delayed of those still to play in its round
    // or, once every one has, of them all; null when there is none.
    private byte? NextOf(IEnumerable<byte> members)
    {
        byte[] ordered = [.. members.OrderBy(_played.Contains).ThenBy(DelayOf).ThenBy(slot => slot)];
        return ordered.Length > 0 ? ordered[0] : null;
    }

    private ulong DelayOf(byte slot) => _delays.GetValueOrDefault(slot);
}

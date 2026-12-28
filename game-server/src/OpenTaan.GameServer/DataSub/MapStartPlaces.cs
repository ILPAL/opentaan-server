namespace OpenTaan.GameServer.DataSub;

/// <summary>The places the client's own file of a map lists for characters to start a match at.</summary>
/// <param name="MapId">The map.</param>
/// <param name="Places">Its places, each on the ground.</param>
public sealed record MapStartPlaces(ushort MapId, IReadOnlyList<StartPlace> Places);

/// <summary>One of a map's own places for a character to start a match at.</summary>
/// <remarks>
/// The map files give each place a number, taken here as the group it belongs to. Nothing in
/// the client uses that number, so what its makers meant by it is not known for certain. But
/// the places that share one are laid out for both teams by themselves, as many for the one
/// as for the other, or nearly.
/// </remarks>
/// <param name="X">Where it is, across the map.</param>
/// <param name="Y">Where it is, down the map.</param>
/// <param name="Team">The team whose characters may start there, 1 or 2, or null for either.</param>
/// <param name="Group">The group of the map's places it belongs to.</param>
public sealed record StartPlace(int X, int Y, byte? Team = null, byte Group = 0);

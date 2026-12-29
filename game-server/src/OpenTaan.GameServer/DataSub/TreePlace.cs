using OpenTaan.Protocol;
using OpenTaan.Protocol.Data;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// A place in the client's records that holds a tree of data, a <see cref="DataNode"/>:
/// either the tree itself, written there for the first time, or one written before it,
/// named by the key the record stream gave it.
/// </summary>
/// <remarks>
/// A tree starts with markers of its own, and the record stream keys trees apart from
/// objects: the first tree written has the key 0, however many objects come before it.
/// </remarks>
/// <param name="TreeKey">The key the record stream gives the tree.</param>
/// <param name="Written">The tree, when it is written here; null when the place names one written before it.</param>
public sealed record TreePlace(ushort TreeKey, DataNode? Written)
{
    /// <summary>The marker that a new tree starts.</summary>
    internal const ushort NewTree = 0x27AA;

    /// <summary>The marker that a place names a tree written before it.</summary>
    internal const ushort TreeReadBefore = 0x27BB;

    /// <summary>
    /// Writes a place that may hold no tree: a flag of 1 and the place, or a flag of 0 for
    /// none, as the client reads one.
    /// </summary>
    internal static void WriteOptional(PacketWriter writer, TreePlace? place)
    {
        writer.WriteBoolean(place is not null);
        if (place is null)
        {
            return;
        }

        writer.WriteUInt16(place.Written is null ? TreeReadBefore : NewTree);
        writer.WriteUInt16(place.TreeKey);
        place.Written?.WriteTo(writer);
    }
}

using OpenTaan.Protocol;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// One row of the client's item drop table: an item, the drop qualities it drops at, and how
/// likely it is at each end of them, as the client weighs its own draws.
/// </summary>
/// <remarks>The client compares and weighs the four numbers as signed.</remarks>
/// <param name="ItemId">The item.</param>
/// <param name="MinQuality">The lowest drop quality the item drops at.</param>
/// <param name="MaxQuality">The highest drop quality the item drops at.</param>
/// <param name="WeightAtMin">How likely the item is at <paramref name="MinQuality"/>, against the other rows.</param>
/// <param name="WeightAtMax">How likely the item is at <paramref name="MaxQuality"/>, against the other rows.</param>
public sealed record ItemDropRow(ushort ItemId, int MinQuality, int MaxQuality, int WeightAtMin, int WeightAtMax)
{
    /// <summary>The bytes one takes in the table.</summary>
    internal const int Size = sizeof(ushort) + (4 * sizeof(int));

    /// <summary>Reads one.</summary>
    internal static ItemDropRow Read(ref PacketReader reader) => new(
        ItemId: reader.ReadUInt16(),
        MinQuality: reader.ReadInt32(),
        MaxQuality: reader.ReadInt32(),
        WeightAtMin: reader.ReadInt32(),
        WeightAtMax: reader.ReadInt32());

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        writer.WriteUInt16(ItemId);
        writer.WriteInt32(MinQuality);
        writer.WriteInt32(MaxQuality);
        writer.WriteInt32(WeightAtMin);
        writer.WriteInt32(WeightAtMax);
    }
}

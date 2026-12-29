using OpenTaan.Protocol;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.DataSub;

/// <summary>A reward of a card of the client's bingo card table, every field of it kept.</summary>
/// <param name="ObjectKey">The key the record stream gives it.</param>
/// <param name="Kind">What it gives, as <see cref="BingoRewardKind"/> numbers it.</param>
/// <param name="ItemIdOrAmount">The item it gives, or how much gold or experience.</param>
/// <param name="Weight">How likely it is, against the card's other rewards.</param>
/// <param name="Quantity">How many of the item it gives.</param>
/// <param name="Variant1">The item's first variant.</param>
/// <param name="Variant2">The item's second variant.</param>
/// <param name="Variant3">The item's third variant.</param>
/// <param name="Days">The days the item lasts, or 0.</param>
/// <param name="Expires">When the item expires, packed as a <see cref="GameDateTime"/> is.</param>
[WireClass("BingoRewardDef")]
public sealed record BingoRewardDef(
    ushort ObjectKey,
    byte Kind,
    uint ItemIdOrAmount,
    uint Weight,
    uint Quantity,
    uint Variant1,
    uint Variant2,
    uint Variant3,
    ushort Days,
    uint Expires)
{
    /// <summary>The bytes one takes in the table.</summary>
    internal const int Size = RecordObject.HeaderSize + sizeof(byte) + (7 * sizeof(uint)) + sizeof(ushort);

    /// <summary>Reads one.</summary>
    internal static BingoRewardDef Read(ref PacketReader reader) => new(
        ObjectKey: RecordObject.ReadHeader<BingoRewardDef>(ref reader),
        Kind: reader.ReadByte(),
        ItemIdOrAmount: reader.ReadUInt32(),
        Weight: reader.ReadUInt32(),
        Quantity: reader.ReadUInt32(),
        Variant1: reader.ReadUInt32(),
        Variant2: reader.ReadUInt32(),
        Variant3: reader.ReadUInt32(),
        Days: reader.ReadUInt16(),
        Expires: reader.ReadUInt32());

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(PacketWriter writer)
    {
        RecordObject.WriteHeader<BingoRewardDef>(writer, ObjectKey);
        writer.WriteByte(Kind);
        writer.WriteUInt32(ItemIdOrAmount);
        writer.WriteUInt32(Weight);
        writer.WriteUInt32(Quantity);
        writer.WriteUInt32(Variant1);
        writer.WriteUInt32(Variant2);
        writer.WriteUInt32(Variant3);
        writer.WriteUInt16(Days);
        writer.WriteUInt32(Expires);
    }
}

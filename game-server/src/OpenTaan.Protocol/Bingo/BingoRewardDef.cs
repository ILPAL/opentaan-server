namespace OpenTaan.Protocol.Bingo;

/// <summary>What a reward of a bingo card gives, as the client numbers it.</summary>
public enum BingoRewardKind : byte
{
    /// <summary>An item.</summary>
    Item = 1,

    /// <summary>Gold.</summary>
    Gold = 2,

    /// <summary>Experience.</summary>
    Experience = 3,
}

/// <summary>The reward a bingo card gives, as the client's card table describes one.</summary>
/// <param name="Kind">What it gives.</param>
/// <param name="ItemIdOrAmount">The item it gives, or how much gold or experience.</param>
/// <param name="Weight">How likely it was, against the card's other rewards.</param>
/// <param name="Quantity">How many of the item it gives.</param>
/// <param name="Variant1">The item's first variant.</param>
/// <param name="Variant2">The item's second variant.</param>
/// <param name="Variant3">The item's third variant.</param>
/// <param name="Days">The days the item lasts, or 0 when that is not how long it lasts.</param>
/// <param name="ExpiresAt">When the item expires.</param>
[WireClass("BingoRewardDef")]
public sealed record BingoRewardDef(
    BingoRewardKind Kind,
    uint ItemIdOrAmount,
    uint Weight,
    uint Quantity,
    uint Variant1,
    uint Variant2,
    uint Variant3,
    ushort Days,
    GameDateTime ExpiresAt)
{
    /// <summary>Bytes one occupies.</summary>
    internal const int Size = sizeof(uint) + sizeof(byte) + (6 * sizeof(uint)) + sizeof(ushort) + sizeof(uint);

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<BingoRewardDef>.RegistryId;

    internal static BingoRewardDef ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        return new BingoRewardDef(
            (BingoRewardKind)reader.ReadByte(),
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadUInt16(),
            GameDateTime.ReadFrom(ref reader));
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Kind);
        writer.WriteUInt32(ItemIdOrAmount);
        writer.WriteUInt32(Weight);
        writer.WriteUInt32(Quantity);
        writer.WriteUInt32(Variant1);
        writer.WriteUInt32(Variant2);
        writer.WriteUInt32(Variant3);
        writer.WriteUInt16(Days);
        ExpiresAt.WriteTo(writer);
    }
}

namespace OpenTaan.Protocol.Items;

/// <summary>One ability of an item: what it changes and by how much.</summary>
/// <remarks>
/// The client keeps abilities as two classes, and marks each with a byte saying which it
/// is. Both follow from <see cref="Type"/>, so neither is kept here, and one that does not
/// match its type is refused as it is read.
/// </remarks>
/// <param name="Type">What it changes, looked up in the client's game data.</param>
/// <param name="Value">By how much.</param>
public readonly record struct ItemOption(byte Type, float Value)
{
    /// <summary>Bytes one occupies: its class's id, its type, the byte marking its class, and its value.</summary>
    internal const int Size = sizeof(uint) + sizeof(byte) + sizeof(byte) + sizeof(float);

    // The first type the client makes a bonus of. Every type below it is an ability.
    private const byte FirstBonusType = 100;

    private static readonly uint AbilityRegistryId = RegistryIds.Of("IoAbility");

    private static readonly uint BonusRegistryId = RegistryIds.Of("IoBonus");

    private bool IsBonus => Type >= FirstBonusType;

    private uint RegistryId => IsBonus ? BonusRegistryId : AbilityRegistryId;

    internal static ItemOption ReadFrom(ref PacketReader reader)
    {
        var registryId = reader.ReadUInt32();
        var type = reader.ReadByte();
        var markedBonus = reader.ReadBoolean();
        var option = new ItemOption(type, reader.ReadSingle());
        if (registryId != option.RegistryId)
        {
            reader.Fail(PacketError.WrongRegistryId);
        }

        if (markedBonus != option.IsBonus)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return option;
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Type);
        writer.WriteBoolean(IsBonus);
        writer.WriteSingle(Value);
    }
}

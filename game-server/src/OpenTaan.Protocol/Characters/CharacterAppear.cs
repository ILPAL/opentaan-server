using OpenTaan.Protocol.Accounts;

namespace OpenTaan.Protocol.Characters;

/// <summary>How a character looks, as the character lists carry it.</summary>
/// <remarks>
/// The client can attach one more object of any type after the parts, behind a
/// presence flag. Nothing this server sends needs it, so it is never sent, and an
/// appearance that carries one is refused as <see cref="PacketError.Unsupported"/>:
/// its size cannot be known without reading it.
/// </remarks>
/// <param name="Gender">The character's gender, which decides the hair, eyes, mouth and clothes the client draws where a part is empty.</param>
/// <param name="BodyId">The body the parts are drawn on. The client has only one, and draws it whatever this says.</param>
/// <param name="WeaponId">The weapon in the character's hand, or 0 for none. The client sets it itself wherever it shows one: to the weapon of the room's slot, or in a match to the one the character plays with.</param>
/// <param name="Slots">The parts, exactly <see cref="AppearanceSlot.Count"/> of them.</param>
[WireClass("CharacterAppear")]
public sealed record CharacterAppear(Gender Gender, uint BodyId, ushort WeaponId, IReadOnlyList<AppearanceSlot> Slots)
{
    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<CharacterAppear>.RegistryId;

    /// <summary>Bytes it occupies: its id, three fields, the parts, and the cleared presence flag.</summary>
    internal const int Size = sizeof(uint) + sizeof(byte) + sizeof(uint) + sizeof(ushort) + AppearanceSlot.TotalSize + sizeof(byte);

    /// <summary>The parts, exactly <see cref="AppearanceSlot.Count"/> of them.</summary>
    public IReadOnlyList<AppearanceSlot> Slots { get; } = AppearanceSlot.Complete(Slots, nameof(Slots));

    /// <summary>Whether <paramref name="other"/> looks the same: the same fields, and the same parts in the same order.</summary>
    /// <remarks>
    /// The parts are compared one by one. A record compares a list by reference, so
    /// without this an appearance read from bytes would never equal the one they were
    /// written from, nor would anything that holds one, such as a room's slot.
    /// </remarks>
    public bool Equals(CharacterAppear? other) =>
        other is not null
        && Gender == other.Gender
        && BodyId == other.BodyId
        && WeaponId == other.WeaponId
        && Slots.SequenceEqual(other.Slots);

    /// <summary>A hash of the fields and every part, consistent with <see cref="Equals(CharacterAppear)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Gender);
        hash.Add(BodyId);
        hash.Add(WeaponId);
        foreach (var slot in Slots)
        {
            hash.Add(slot);
        }

        return hash.ToHashCode();
    }

    internal static CharacterAppear ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        var gender = (Gender)reader.ReadByte();
        var bodyId = reader.ReadUInt32();
        var weaponId = reader.ReadUInt16();
        var slots = AppearanceSlot.ReadAll(ref reader);
        if (reader.ReadBoolean())
        {
            reader.Fail(PacketError.Unsupported);
        }

        return new CharacterAppear(gender, bodyId, weaponId, slots);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteByte((byte)Gender);
        writer.WriteUInt32(BodyId);
        writer.WriteUInt16(WeaponId);
        AppearanceSlot.WriteAll(writer, Slots);
        writer.WriteBoolean(false);
    }
}

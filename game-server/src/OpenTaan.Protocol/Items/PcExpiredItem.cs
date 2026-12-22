using System.Buffers;

namespace OpenTaan.Protocol.Items;

/// <summary>An item that has expired, and when.</summary>
/// <param name="ItemId">What it is, looked up in the client's game data.</param>
/// <param name="ExpiredAt">When it expired.</param>
public readonly record struct ExpiredItem(uint ItemId, GameDateTime ExpiredAt);

/// <summary>The answer to <see cref="PqUpdateExpiredInventory"/>: the items of that inventory that have expired.</summary>
/// <remarks>
/// <para>
/// The wire carries the items' ids and their dates as two lists, one after the other,
/// with an id and a date for each item. The client does not check the slot: the server
/// must only ever send one the connection holds.
/// </para>
/// <para>
/// Telling the client changes nothing on the server: removing the items, and sending
/// the inventory without them, is the server's own work.
/// </para>
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="Items">The items that have expired, if any.</param>
[WireClass("PcExpiredItem")]
public sealed record PcExpiredItem(byte CharacterSlot, IReadOnlyList<ExpiredItem> Items) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcExpiredItem>.RegistryId;

    /// <summary>The items that have expired, if any.</summary>
    public IReadOnlyList<ExpiredItem> Items { get; } = Items ?? throw new ArgumentNullException(nameof(Items));

    /// <summary>Whether <paramref name="other"/> names the same slot and the same items in the same order.</summary>
    public bool Equals(PcExpiredItem? other) =>
        other is not null && CharacterSlot == other.CharacterSlot && Items.SequenceEqual(other.Items);

    /// <summary>A hash of the slot and every item, consistent with <see cref="Equals(PcExpiredItem)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(CharacterSlot);
        foreach (var item in Items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    /// <remarks>Two lists of different lengths pair no items, and are refused as <see cref="PacketError.UnexpectedValue"/>.</remarks>
    public static PacketReadResult<PcExpiredItem> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var itemIds = reader.ReadList(sizeof(uint), static (ref PacketReader element) => element.ReadUInt32());
        var expiredAt = reader.ReadList(sizeof(uint), GameDateTime.ReadFrom);
        if (itemIds.Length != expiredAt.Length)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reader.Finish(new PcExpiredItem(characterSlot, [.. itemIds.Zip(expiredAt, static (id, at) => new ExpiredItem(id, at))]));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteList(Items, static (list, item) => list.WriteUInt32(item.ItemId));
        writer.WriteList(Items, static (list, item) => item.ExpiredAt.WriteTo(list));
    }
}

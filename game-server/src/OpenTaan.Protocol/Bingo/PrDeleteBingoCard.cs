using System.Buffers;

namespace OpenTaan.Protocol.Bingo;

/// <summary>The answer to a <see cref="PqDeleteBingoCard"/>.</summary>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="CardId">The card that is gone, which the client drops, or null when the request is refused.</param>
[WireClass("PrDeleteBingoCard")]
public sealed record PrDeleteBingoCard(byte CharacterSlot, uint? CardId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrDeleteBingoCard>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrDeleteBingoCard> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var refused = reader.ReadBoolean();
        uint? cardId = refused ? null : reader.ReadUInt32();
        return reader.Finish(new PrDeleteBingoCard(characterSlot, cardId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteBoolean(CardId is null);
        if (CardId is { } cardId)
        {
            writer.WriteUInt32(cardId);
        }
    }
}

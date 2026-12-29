using System.Buffers;

namespace OpenTaan.Protocol.Bingo;

/// <summary>The client asks for the reward of a bingo card that is complete.</summary>
/// <remarks>
/// The client sends no other bingo request until an answer comes, so each one is answered
/// with <see cref="PrRewardBingoCard"/>.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="CardId">The card's <see cref="BingoCard.CardId"/>.</param>
[WireClass("PqRewardBingoCard")]
public sealed record PqRewardBingoCard(byte CharacterSlot, uint CardId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqRewardBingoCard>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqRewardBingoCard> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var cardId = reader.ReadUInt32();
        return reader.Finish(new PqRewardBingoCard(characterSlot, cardId));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(CardId);
    }
}

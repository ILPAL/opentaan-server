using System.Buffers;

namespace OpenTaan.Protocol.Bingo;

/// <summary>The client asks to throw a bingo card away.</summary>
/// <remarks>
/// The client sends one on its own as soon as it is given a card's reward, and drops the card
/// only once <see cref="PrDeleteBingoCard"/> says it is gone.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="CardId">The card's <see cref="BingoCard.CardId"/>.</param>
/// <param name="AfterReward">Whether the client sends it on its own, after a reward, and not for the player.</param>
[WireClass("PqDeleteBingoCard")]
public sealed record PqDeleteBingoCard(byte CharacterSlot, uint CardId, bool AfterReward) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqDeleteBingoCard>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqDeleteBingoCard> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var cardId = reader.ReadUInt32();
        var afterReward = reader.ReadBoolean();
        return reader.Finish(new PqDeleteBingoCard(characterSlot, cardId, afterReward));
    }

    /// <summary>Writes the body, as the client would.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteUInt32(CardId);
        writer.WriteBoolean(AfterReward);
    }
}

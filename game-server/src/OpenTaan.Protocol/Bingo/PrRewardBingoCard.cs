using System.Buffers;

namespace OpenTaan.Protocol.Bingo;

/// <summary>The answer to a <see cref="PqRewardBingoCard"/>: the reward given, or that none was.</summary>
/// <remarks>
/// On a reward the client asks for the card to be deleted, with a
/// <see cref="PqDeleteBingoCard"/> of its own. The reward itself changes nothing there: what
/// it gives arrives in the inventory or the balance the server sends.
/// </remarks>
/// <param name="CharacterSlot">The account's place in the login, whose character this is.</param>
/// <param name="CardId">The card's <see cref="BingoCard.CardId"/>.</param>
/// <param name="Reward">What the card gave, or null when the claim is refused.</param>
[WireClass("PrRewardBingoCard")]
public sealed record PrRewardBingoCard(byte CharacterSlot, uint CardId, BingoRewardDef? Reward) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrRewardBingoCard>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrRewardBingoCard> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterSlot = reader.ReadByte();
        var refused = reader.ReadBoolean();
        var cardId = reader.ReadUInt32();
        var reward = refused ? null : BingoRewardDef.ReadFrom(ref reader);
        return reader.Finish(new PrRewardBingoCard(characterSlot, cardId, reward));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(CharacterSlot);
        writer.WriteBoolean(Reward is null);
        writer.WriteUInt32(CardId);
        Reward?.WriteTo(writer);
    }
}

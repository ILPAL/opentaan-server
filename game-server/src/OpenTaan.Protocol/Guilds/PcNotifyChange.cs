using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Makes a client forget the guild it has, when it names that client's own first character.</summary>
/// <remarks>
/// Never send it just before <see cref="PcUpdateGuild"/>: the client counts its updates to know
/// when to draw its member list again, and this starts the count over, so the list can be left as
/// it was. A member who leaves or is expelled needs only <see cref="PrQuitGuild"/>.
/// </remarks>
/// <param name="ChangeFlags">What changed; the client acts only when <see cref="ForgetGuild"/> is set.</param>
/// <param name="CharacterId">The character it is about.</param>
[WireClass("PcNotifyChange")]
public sealed record PcNotifyChange(uint ChangeFlags, uint CharacterId) : IPacket
{
    /// <summary>The flag of <see cref="ChangeFlags"/> that makes the client forget its guild.</summary>
    public const uint ForgetGuild = 2;

    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcNotifyChange>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcNotifyChange> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var changeFlags = reader.ReadUInt32();
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PcNotifyChange(changeFlags, characterId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(ChangeFlags);
        writer.WriteUInt32(CharacterId);
    }
}

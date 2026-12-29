using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Says how a member's leaving or expulsion ended, as a dialog.</summary>
/// <remarks>
/// A client whose own first character <see cref="CharacterId"/> names forgets its guild when the
/// result is <see cref="QuitGuildResult.Left"/> or <see cref="QuitGuildResult.Expelled"/>. So it is
/// the answer to <see cref="PqQuitGuild"/>, and also what an expelled player is sent.
/// </remarks>
/// <param name="Result">Whether the character is out of the guild, and if not, why.</param>
/// <param name="CharacterId">The character that was to go.</param>
[WireClass("PrQuitGuild")]
public sealed record PrQuitGuild(QuitGuildResult Result, uint CharacterId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrQuitGuild>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrQuitGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (QuitGuildResult)reader.ReadUInt32();
        var characterId = reader.ReadUInt32();
        return reader.Finish(new PrQuitGuild(result, characterId));
    }

    /// <summary>Writes the body.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Result"/> is not one the enum names.</exception>
    public void Write(IBufferWriter<byte> destination)
    {
        DialogStatus.EnsureKnown(Result);

        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Result);
        writer.WriteUInt32(CharacterId);
    }
}

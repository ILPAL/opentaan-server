using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqGuildMemberGrade"/>. The client shows a dialog only for a refusal.</summary>
/// <param name="Result">Whether the member's grade changed, and if not, why.</param>
[WireClass("PrGuildMemberGrade")]
public sealed record PrGuildMemberGrade(GuildMemberGradeResult Result) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrGuildMemberGrade>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrGuildMemberGrade> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (GuildMemberGradeResult)reader.ReadUInt32();
        return reader.Finish(new PrGuildMemberGrade(result));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Result);
    }
}

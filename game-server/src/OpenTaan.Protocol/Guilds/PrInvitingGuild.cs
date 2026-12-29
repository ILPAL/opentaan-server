using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqInvitingGuild"/>, shown as a dialog: whether the invitation went out.</summary>
/// <remarks>
/// What the invited player makes of it comes later, in <see cref="PcInvitedGuild"/>.
/// </remarks>
/// <param name="Result">Whether the character was invited, and if not, why.</param>
[WireClass("PrInvitingGuild")]
public sealed record PrInvitingGuild(InviteToGuildResult Result) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrInvitingGuild>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PrInvitingGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var result = (InviteToGuildResult)reader.ReadUInt32();
        return reader.Finish(new PrInvitingGuild(result));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Result);
    }
}

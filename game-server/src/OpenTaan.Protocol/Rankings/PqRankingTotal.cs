using System.Buffers;

namespace OpenTaan.Protocol.Rankings;

/// <summary>Asks how many pages a ranking has.</summary>
/// <remarks>
/// The client sends one for each <see cref="RankingKind"/> whenever a player opens the ranking,
/// also when it has no tab for the teams. Like every request about a ranking, it comes on the messenger.
/// </remarks>
/// <param name="Kind">The ranking.</param>
[WireClass("PqRankingTotal")]
public sealed record PqRankingTotal(RankingKind Kind) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqRankingTotal>.RegistryId;

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqRankingTotal> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var kind = (RankingKind)reader.ReadUInt32();
        return reader.Finish(new PqRankingTotal(kind));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32((uint)Kind);
    }
}

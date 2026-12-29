using System.Buffers;

namespace OpenTaan.Protocol.Rooms;

/// <summary>The room has another grade: sent to everyone in it, whose clients show it at once.</summary>
/// <remarks>A player who enters later has it from <see cref="GameSessionInfo.Grade"/>, as the lobby does from its list.</remarks>
/// <param name="Grade">The room's grade now, as in <see cref="GameSessionInfo.Grade"/>.</param>
[WireClass("PcGameSession_UpdateRoomGrade")]
public sealed record PcGameSessionUpdateRoomGrade(byte Grade) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcGameSessionUpdateRoomGrade>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcGameSessionUpdateRoomGrade> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var grade = reader.ReadByte();
        return reader.Finish(new PcGameSessionUpdateRoomGrade(grade));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Grade);
    }
}

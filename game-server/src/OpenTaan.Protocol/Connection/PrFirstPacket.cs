using System.Buffers;

namespace OpenTaan.Protocol.Connection;

/// <summary>The answer to <see cref="PqFirstPacket"/>.</summary>
/// <remarks>
/// No recorded session carries one, so the layout comes from the client's own reader.
/// A real client answered with status 0 goes on to log in; what it does with other
/// values is not established yet.
/// </remarks>
/// <param name="Status">0 lets the client go on to log in.</param>
/// <param name="ServerTime">
/// The server's time now. The client counts on from it for as long as it runs, and its
/// count is the time it holds every date it is sent against: when items expire, and
/// which of its own dated pictures it shows.
/// </param>
/// <param name="TrailingBool">Read by the client and discarded. Send 0.</param>
[WireClass("PrFirstPacket")]
public sealed record PrFirstPacket(byte Status, GameDateTime ServerTime, byte TrailingBool = 0) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PrFirstPacket>.RegistryId;

    /// <summary>Reads a body the server sent. The server never receives this packet; tests do.</summary>
    public static PacketReadResult<PrFirstPacket> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var status = reader.ReadByte();
        var serverTime = GameDateTime.ReadFrom(ref reader);
        var trailingBool = reader.ReadByte();
        return reader.Finish(new PrFirstPacket(status, serverTime, trailingBool));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteByte(Status);
        ServerTime.WriteTo(writer);
        writer.WriteByte(TrailingBool);
    }
}

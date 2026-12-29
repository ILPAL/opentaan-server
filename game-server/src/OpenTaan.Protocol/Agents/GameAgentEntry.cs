using OpenTaan.Protocol.Accounts;

namespace OpenTaan.Protocol.Agents;

/// <summary>A named endpoint in the agent list, identified by an entry key.</summary>
/// <remarks>The entry is written inline with no registry id of its own.</remarks>
public sealed record GameAgentEntry(string Name, uint Key, ConnectionAddress ServerAddress)
{
    internal const int MinimumSize = 2 * sizeof(uint) + ConnectionAddress.Size;

    public ConnectionAddress ServerAddress { get; } = ServerAddress ?? throw new ArgumentNullException(nameof(ServerAddress));

    internal static GameAgentEntry ReadFrom(ref PacketReader reader)
    {
        var name = reader.ReadUtf16String();
        var key = reader.ReadUInt32();
        var address = ConnectionAddress.ReadFrom(ref reader);
        return new GameAgentEntry(name, key, address);
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUtf16String(Name);
        writer.WriteUInt32(Key);
        ServerAddress.WriteTo(writer);
    }
}

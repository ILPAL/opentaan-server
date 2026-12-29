using System.Buffers;
using OpenTaan.Protocol.Accounts;

namespace OpenTaan.Protocol.Agents;

/// <summary>The first packet the client sends on a new agent connection.</summary>
/// <param name="AccountId">The first account id from the game connection's login reply.</param>
/// <param name="CharacterId">The first selected character id from the character selection reply.</param>
/// <param name="PlayerId">The local player id from the login reply.</param>
/// <param name="ServerAddress">The game server address the client echoes, with the port set to zero.</param>
[WireClass("PqLoginAgent")]
public sealed record PqLoginAgent(uint AccountId, uint CharacterId, uint PlayerId, ConnectionAddress ServerAddress) : IPacket
{
    /// <summary>Bytes occupied by this packet, including the registry id.</summary>
    public const int BodySize = 4 * sizeof(uint) + ConnectionAddress.Size;

    public static uint RegistryId => WireIdentity<PqLoginAgent>.RegistryId;

    public ConnectionAddress ServerAddress { get; } = ServerAddress ?? throw new ArgumentNullException(nameof(ServerAddress));

    public static PacketReadResult<PqLoginAgent> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var accountId = reader.ReadUInt32();
        var characterId = reader.ReadUInt32();
        var playerId = reader.ReadUInt32();
        var serverAddress = ConnectionAddress.ReadFrom(ref reader);
        return reader.Finish(new PqLoginAgent(accountId, characterId, playerId, serverAddress));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(AccountId);
        writer.WriteUInt32(CharacterId);
        writer.WriteUInt32(PlayerId);
        ServerAddress.WriteTo(writer);
    }
}

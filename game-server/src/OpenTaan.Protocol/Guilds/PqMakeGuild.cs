using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Asks to found a guild with the player's first character as its master.</summary>
/// <remarks>
/// The client checks the name as it checks a character's before it asks. Like every request about
/// guilds, it is sent on the messenger, and the client sends no other until one is answered.
/// </remarks>
/// <param name="GuildName">The name the guild is to have.</param>
[WireClass("PqMakeGuild")]
public sealed record PqMakeGuild(string GuildName) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqMakeGuild>.RegistryId;

    /// <summary>The name the guild is to have.</summary>
    public string GuildName { get; } = GuildName ?? throw new ArgumentNullException(nameof(GuildName));

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqMakeGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var guildName = reader.ReadUtf16String();
        return reader.Finish(new PqMakeGuild(guildName));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(GuildName);
    }
}

using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Asks to invite a character into the player's guild, by name.</summary>
/// <param name="CharacterName">The character to invite, as the player typed it.</param>
/// <param name="GuildId">The guild the client has the player in.</param>
[WireClass("PqInvitingGuild")]
public sealed record PqInvitingGuild(string CharacterName, uint GuildId) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PqInvitingGuild>.RegistryId;

    /// <summary>The character to invite, as the player typed it.</summary>
    public string CharacterName { get; } = CharacterName ?? throw new ArgumentNullException(nameof(CharacterName));

    /// <summary>Reads a body the client sent.</summary>
    public static PacketReadResult<PqInvitingGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var characterName = reader.ReadUtf16String();
        var guildId = reader.ReadUInt32();
        return reader.Finish(new PqInvitingGuild(characterName, guildId));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUtf16String(CharacterName);
        writer.WriteUInt32(GuildId);
    }
}

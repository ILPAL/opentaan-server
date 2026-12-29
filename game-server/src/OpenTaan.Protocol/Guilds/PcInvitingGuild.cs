using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Asks a player whether to join a guild.</summary>
/// <remarks>
/// The client keeps invitations in a queue and asks about one at a time, in a dialog on any
/// screen with a guild panel, a match's included. It drops an open dialog as it changes
/// screen, so the answer, <see cref="PaInvitingGuild"/>, can come long after, or never.
/// </remarks>
/// <param name="GuildId">The guild, which the answer names.</param>
/// <param name="InviterName">The character inviting.</param>
/// <param name="GuildName">The guild's name.</param>
[WireClass("PcInvitingGuild")]
public sealed record PcInvitingGuild(uint GuildId, string InviterName, string GuildName) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcInvitingGuild>.RegistryId;

    /// <summary>The character inviting.</summary>
    public string InviterName { get; } = InviterName ?? throw new ArgumentNullException(nameof(InviterName));

    /// <summary>The guild's name.</summary>
    public string GuildName { get; } = GuildName ?? throw new ArgumentNullException(nameof(GuildName));

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcInvitingGuild> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var guildId = reader.ReadUInt32();
        var inviterName = reader.ReadUtf16String();
        var guildName = reader.ReadUtf16String();
        return reader.Finish(new PcInvitingGuild(guildId, inviterName, guildName));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteUInt32(GuildId);
        writer.WriteUtf16String(InviterName);
        writer.WriteUtf16String(GuildName);
    }
}

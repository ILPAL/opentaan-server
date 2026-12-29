using System.Buffers;

namespace OpenTaan.Protocol.Guilds;

/// <summary>Tells a member which members of its guild are online: all of them, every time.</summary>
/// <remarks>
/// <para>
/// The client compares the list with the last one, and says in the chat who came online and
/// who went. A member not in it is shown as offline.
/// </para>
/// <para>
/// Send it only to a client that was sent its guild, in <see cref="PcUpdateGuild"/>, and has
/// not left it since: the client looks the members up in that guild without checking that it
/// has one, and a client with none fails.
/// </para>
/// </remarks>
/// <param name="Members">The members online, the recipient included.</param>
[WireClass("PcNotifyConnect")]
public sealed record PcNotifyConnect(IReadOnlyList<OnlineGuildMember> Members) : IPacket
{
    /// <summary>The id that leads the body, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<PcNotifyConnect>.RegistryId;

    /// <summary>The members online, the recipient included.</summary>
    public IReadOnlyList<OnlineGuildMember> Members { get; } = Members ?? throw new ArgumentNullException(nameof(Members));

    /// <summary>Whether both name the same members, in the same order and places.</summary>
    public bool Equals(PcNotifyConnect? other) => other is not null && Members.SequenceEqual(other.Members);

    /// <summary>A hash of every member, consistent with <see cref="Equals(PcNotifyConnect)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var member in Members)
        {
            hash.Add(member);
        }

        return hash.ToHashCode();
    }

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    public static PacketReadResult<PcNotifyConnect> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);

        // The members and their places are two lists, which the client pairs by position.
        var characterIds = reader.ReadList(sizeof(uint), static (ref PacketReader elements) => elements.ReadUInt32());
        var locations = reader.ReadList(sizeof(uint), static (ref PacketReader elements) => elements.ReadUtf16String());
        if (characterIds.Length != locations.Length)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reader.Finish(new PcNotifyConnect(
            [.. characterIds.Zip(locations, static (characterId, location) => new OnlineGuildMember(characterId, location))]));
    }

    /// <summary>Writes the body.</summary>
    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteList(Members, static (list, member) => list.WriteUInt32(member.CharacterId));
        writer.WriteList(Members, static (list, member) => list.WriteUtf16String(member.Location));
    }
}

using System.Buffers;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Protocol.Agents;

/// <summary>The answer to <see cref="PqUserInfo"/>: the character asked about, or <see cref="NotFound"/>.</summary>
/// <remarks>
/// <para>
/// The client draws the character only when it has both <see cref="Character"/> and
/// <see cref="Appearance"/>; without the character it says there is no such player. Each
/// copy that arrives opens or closes its view of the character, so send one per request
/// and never unasked.
/// </para>
/// <para>
/// There are no guilds yet, so <see cref="GuildName"/> is empty and <see cref="Field1C"/>
/// is 0, as is the character's own guild name; an empty name hides the guild line. When
/// guilds come, fill all three from the character's guild.
/// </para>
/// </remarks>
/// <param name="Character">The character's name, progress and record, or null when there is no such character.</param>
/// <param name="Appearance">How the character looks, or null when there is no such character.</param>
/// <param name="GuildName">The character's guild, shown with <see cref="Field1C"/>; empty hides both.</param>
/// <param name="Field1C">
/// A number the client shows in brackets after <see cref="GuildName"/>. Meaning not
/// established yet.
/// </param>
[WireClass("PrUserInfo")]
public sealed record PrUserInfo(CharacterInfo? Character, CharacterAppear? Appearance, string GuildName, uint Field1C) : IPacket
{
    /// <summary>The answer when there is no such character.</summary>
    public static PrUserInfo NotFound { get; } = new(null, null, string.Empty, 0);

    public static uint RegistryId => WireIdentity<PrUserInfo>.RegistryId;

    /// <summary>The character's guild, or empty outside one.</summary>
    public string GuildName { get; } = GuildName ?? throw new ArgumentNullException(nameof(GuildName));

    /// <summary>Reads a body the server sent. The server never receives this packet; tests and replays do.</summary>
    /// <remarks>Behind each presence flag the client takes an object of any class; this reads only the class it expects there.</remarks>
    public static PacketReadResult<PrUserInfo> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var character = reader.ReadBoolean() ? CharacterInfo.ReadFrom(ref reader) : null;
        var appearance = reader.ReadBoolean() ? CharacterAppear.ReadFrom(ref reader) : null;
        var guildName = reader.ReadUtf16String();
        var field1C = reader.ReadUInt32();
        return reader.Finish(new PrUserInfo(character, appearance, guildName, field1C));
    }

    public void Write(IBufferWriter<byte> destination)
    {
        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteBoolean(Character is not null);
        Character?.WriteTo(writer);
        writer.WriteBoolean(Appearance is not null);
        Appearance?.WriteTo(writer);
        writer.WriteUtf16String(GuildName);
        writer.WriteUInt32(Field1C);
    }
}

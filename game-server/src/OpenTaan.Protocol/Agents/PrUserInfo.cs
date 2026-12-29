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
/// The character carries its guild's name too, but the client draws the guild line only from
/// <see cref="GuildName"/> and <see cref="GuildPlace"/>, and hides it when the name is empty.
/// </para>
/// </remarks>
/// <param name="Character">The character's name, progress and record, or null when there is no such character.</param>
/// <param name="Appearance">How the character looks, or null when there is no such character.</param>
/// <param name="GuildName">The character's guild, shown with <see cref="GuildPlace"/>; empty hides both.</param>
/// <param name="GuildPlace">
/// The number the client shows in brackets after <see cref="GuildName"/>. Nothing in the
/// client says what it is; this server sends the guild's place among the guilds.
/// </param>
[WireClass("PrUserInfo")]
public sealed record PrUserInfo(CharacterInfo? Character, CharacterAppear? Appearance, string GuildName, uint GuildPlace) : IPacket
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
        var guildPlace = reader.ReadUInt32();
        return reader.Finish(new PrUserInfo(character, appearance, guildName, guildPlace));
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
        writer.WriteUInt32(GuildPlace);
    }
}

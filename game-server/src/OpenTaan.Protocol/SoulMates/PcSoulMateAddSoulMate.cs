using System.Buffers;
using OpenTaan.Protocol.Characters;

namespace OpenTaan.Protocol.SoulMates;

/// <summary>Populates the client's relationship cache with up to two soul mates.</summary>
/// <remarks>The client reads appearances and status text by position. Its writer sends the same online status list twice.</remarks>
[WireClass("PcSoulMate_AddSoulMate")]
public sealed record PcSoulMateAddSoulMate(
    IReadOnlyList<SoulMateInfo> MateInfos,
    IReadOnlyList<CharacterAppear> Appearances,
    IReadOnlyList<uint> OnlineMateIds,
    IReadOnlyList<string> OnlineStatusTexts) : IPacket
{
    public static uint RegistryId => WireIdentity<PcSoulMateAddSoulMate>.RegistryId;

    public static PacketReadResult<PcSoulMateAddSoulMate> TryRead(ReadOnlySpan<byte> body)
    {
        var reader = new PacketReader(body);
        reader.ExpectRegistryId(RegistryId);
        var mates = reader.ReadList(SoulMateInfo.MinimumSize, SoulMateInfo.ReadFrom);
        var appearances = reader.ReadList(CharacterAppear.Size, CharacterAppear.ReadFrom);
        var onlineMateIds = reader.ReadList(sizeof(uint), static (ref PacketReader elements) => elements.ReadUInt32());
        var texts = reader.ReadList(sizeof(uint), static (ref PacketReader elements) => elements.ReadUtf16String());
        var repeatedTexts = reader.ReadList(sizeof(uint), static (ref PacketReader elements) => elements.ReadUtf16String());
        var packet = new PcSoulMateAddSoulMate(mates, appearances, onlineMateIds, texts);
        if (!texts.SequenceEqual(repeatedTexts, StringComparer.Ordinal) || !packet.ListsAreAligned())
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reader.Finish(packet);
    }

    public void Write(IBufferWriter<byte> destination)
    {
        if (!ListsAreAligned())
        {
            throw new InvalidOperationException("Every soul mate needs an appearance, and every online mate needs one status.");
        }

        var writer = new PacketWriter(destination);
        writer.WriteUInt32(RegistryId);
        writer.WriteList(MateInfos, static (list, mate) => mate.WriteTo(list));
        writer.WriteList(Appearances, static (list, appearance) => appearance.WriteTo(list));
        writer.WriteList(OnlineMateIds, static (list, mateId) => list.WriteUInt32(mateId));
        writer.WriteList(OnlineStatusTexts, static (list, statusText) => list.WriteUtf16String(statusText));
        writer.WriteList(OnlineStatusTexts, static (list, statusText) => list.WriteUtf16String(statusText));
    }

    private bool ListsAreAligned() =>
        MateInfos.Count <= 2
        && MateInfos.Count == Appearances.Count
        && OnlineMateIds.Count == OnlineStatusTexts.Count
        && OnlineMateIds.Count <= MateInfos.Count
        && OnlineMateIds.All(id => MateInfos.Any(mate => mate.MateId == id));
}

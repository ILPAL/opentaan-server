using System.Buffers.Binary;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.Tests.Conformance;

/// <summary>Recorded requests that carry bytes no client writes, and the requests a client sends in their place.</summary>
/// <remarks>
/// <para>
/// The request for a room's captains to be chosen carries one byte after its id.
/// The client writes the id alone.
/// </para>
/// <para>
/// A <see cref="PcQuestFriend"/> repeats the objective's condition, from 1 to 3.
/// The replay sends <see cref="PlayWithCondition.Friend"/> in place of the recorded 0.
/// Both requests are checked to be refused as recorded.
/// </para>
/// </remarks>
internal static class ScriptedRequests
{
    /// <summary>The request as the client sends it, unchanged unless it carries bytes the client never writes.</summary>
    public static byte[] AsTheClientSendsIt(byte[] recorded) => AsTheClientSendsIt(recorded, out _);

    /// <summary>Also gives the error the codec should report for the request as recorded.</summary>
    public static byte[] AsTheClientSendsIt(byte[] recorded, out PacketError refusal)
    {
        refusal = PacketError.None;
        if (recorded.Length <= sizeof(uint))
        {
            return recorded;
        }

        var id = BinaryPrimitives.ReadUInt32LittleEndian(recorded);
        if (id == PqGameSessionChiefDecision.RegistryId)
        {
            refusal = PacketError.TrailingBytes;
            return recorded[..sizeof(uint)];
        }

        const int ConditionOffset = sizeof(uint) + sizeof(byte) + sizeof(uint);
        if (id == PcQuestFriend.RegistryId && recorded.Length == ConditionOffset + (2 * sizeof(uint))
            && BinaryPrimitives.ReadUInt32LittleEndian(recorded.AsSpan(ConditionOffset)) == 0)
        {
            refusal = PacketError.UnexpectedValue;
            var report = recorded.ToArray();
            BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(ConditionOffset), (uint)PlayWithCondition.Friend);
            return report;
        }

        return recorded;
    }
}

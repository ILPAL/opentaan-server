using System.Collections.Frozen;

namespace OpenTaan.Protocol.Quests;

/// <summary>One thing a quest asks of a character, done once <see cref="Count"/> reaches <see cref="Target"/>.</summary>
/// <remarks>
/// Each kind is a class of its own on the wire and carries its kind as a number too.
/// With <c>MustWin</c> set only a win counts. Otherwise playing to the end is enough.
/// </remarks>
/// <param name="Field08">Meaning not established yet.</param>
/// <param name="Step">
/// Step 0 is always under way, as is the quest's <see cref="QuestInfo.CurrentStep"/>.
/// The client shows earlier steps as done and later ones as yet to begin.
/// </param>
/// <param name="Count">How many times the character has done it.</param>
/// <param name="Target">How many times the quest asks for.</param>
/// <param name="Field10">The client reads this only for a kind this server does not have. It is 0 here.</param>
public abstract record QuestObjective(byte Field08, byte Step, ushort Count, ushort Target, uint Field10)
{
    /// <summary>The fewest bytes an objective occupies, its id and the fields every kind has.</summary>
    internal const int MinimumSize = sizeof(uint) + (3 * sizeof(byte)) + (2 * sizeof(ushort)) + sizeof(uint);

    // Stands in for an objective only after the read has failed.
    private static readonly QuestObjective Unread = new QOjtParamKillEnemy(0, 0, 0, 0, 0);

    private static readonly FrozenDictionary<uint, KindReader> Kinds = new Dictionary<uint, KindReader>
    {
        [QOjtParamGameMap.RegistryId] = QOjtParamGameMap.ReadRest,
        [QOjtParamGameWeapon.RegistryId] = QOjtParamGameWeapon.ReadRest,
        [QOjtParamGameType.RegistryId] = QOjtParamGameType.ReadRest,
        [QOjtParamEmotion.RegistryId] = QOjtParamEmotion.ReadRest,
        [QOjtParamFriend.RegistryId] = QOjtParamFriend.ReadRest,
        [QOjtParamEatItemBox.RegistryId] = QOjtParamEatItemBox.ReadRest,
        [QOjtParamKillEnemy.RegistryId] = QOjtParamKillEnemy.ReadRest,
        [QOjtParamGuildPoint.RegistryId] = QOjtParamGuildPoint.ReadRest,
        [QOjtParamAchieveLevel.RegistryId] = QOjtParamAchieveLevel.ReadRest,
    }.ToFrozenDictionary();

    private delegate QuestObjective KindReader(ref PacketReader reader, in Common common);

    /// <summary>The kind of objective, as the wire numbers it.</summary>
    public abstract byte Kind { get; }

    /// <summary>The id that leads this kind, computed from its wire name.</summary>
    private protected abstract uint KindRegistryId { get; }

    internal static QuestObjective ReadFrom(ref PacketReader reader)
    {
        var id = reader.ReadUInt32();
        if (reader.Error != PacketError.None)
        {
            return Unread;
        }

        if (!Kinds.TryGetValue(id, out var readRest))
        {
            reader.Fail(id == RegistryIds.Of("QOjtParamLetter") || id == RegistryIds.Of("QOjtParamBuyItem")
                ? PacketError.Unsupported
                : PacketError.WrongRegistryId);
            return Unread;
        }

        var field08 = reader.ReadByte();
        var kind = reader.ReadByte();
        var common = new Common(field08, reader.ReadByte(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt32());
        var objective = readRest(ref reader, in common);
        if (kind != objective.Kind)
        {
            reader.Fail(PacketError.UnexpectedValue);
        }

        return reader.Error == PacketError.None ? objective : Unread;
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(KindRegistryId);
        writer.WriteByte(Field08);
        writer.WriteByte(Kind);
        writer.WriteByte(Step);
        writer.WriteUInt16(Count);
        writer.WriteUInt16(Target);
        writer.WriteUInt32(Field10);
        WriteRest(writer);
    }

    /// <summary>Writes any fields this kind adds after the ones every objective has.</summary>
    private protected abstract void WriteRest(PacketWriter writer);

    /// <summary>The fields read before the ones each kind adds.</summary>
    internal readonly record struct Common(byte Field08, byte Step, ushort Count, ushort Target, uint Field10);
}

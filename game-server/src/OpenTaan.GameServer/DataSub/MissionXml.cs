using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace OpenTaan.GameServer.DataSub;

/// <summary>The client's own file of a mission, which is XML: how many turns its levels allow.</summary>
/// <remarks>
/// The file also holds the mission's enemies, what they say and where they stand, which every
/// client plays for itself. This server reads only the turns, and skips the rest. Each value
/// is the text of an element. Reading refuses a value that is missing, there twice or no
/// number its field holds, and a document type, so that no entity is ever expanded.
/// </remarks>
public static class MissionXml
{
    /// <summary>The name of the file's root.</summary>
    public const string RootName = "mission";

    // The names of the difficulties, from the easiest.
    private static readonly string[] Grades = ["easy", "normal", "hard"];

    /// <summary>Reads the turns.</summary>
    /// <param name="xml">The whole file.</param>
    /// <param name="mission">The mission's turns, or null when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> xml, out MissionTurns? mission)
    {
        MissionTurns? read = null;
        var refusal = ClientDataXml.TryRead(xml, RootName, root => read = new MissionTurns(
            [.. root.Elements("level").Select(LevelOf)],
            [.. root.Elements("difficulty").Select(DifficultyOf)]));
        mission = read;
        return refusal;
    }

    private static MissionLevelTurns LevelOf(XElement level) => new(
        Number<byte>(level, "index", NumberStyles.None),
        Number<ushort>(level, "baseturn", NumberStyles.None),
        Number<ushort>(level, "playerturn", NumberStyles.None));

    private static MissionDifficultyTurns DifficultyOf(XElement difficulty)
    {
        var grade = Text(difficulty, "grade");
        var place = Array.IndexOf(Grades, grade);
        return place < 0
            ? throw ClientDataXml.Refusal(difficulty, $"{difficulty.Name}'s grade is {grade}, not one of {string.Join(", ", Grades)}")
            : new MissionDifficultyTurns(
                (byte)place,
                Number<float>(difficulty, "baseturn", NumberStyles.AllowDecimalPoint),
                Number<float>(difficulty, "playerturn", NumberStyles.AllowDecimalPoint));
    }

    private static T Number<T>(XElement parent, string name, NumberStyles style)
        where T : INumberBase<T>
    {
        var text = Text(parent, name);
        return T.TryParse(text, style, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw ClientDataXml.Refusal(parent, $"{parent.Name}'s {name} is {text}, which is no number its field holds");
    }

    // The text of the one element of that name in parent itself: an enemy in it has elements of the same names.
    private static string Text(XElement parent, string name) => parent.Elements(name).Take(2).ToArray() switch
    {
        [var only] => only.Value.Trim(),
        [] => throw ClientDataXml.Refusal(parent, $"{parent.Name} has no {name}"),
        _ => throw ClientDataXml.Refusal(parent, $"{parent.Name} has more than one {name}"),
    };
}

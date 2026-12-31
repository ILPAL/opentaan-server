namespace OpenTaan.GameServer.Quests;

/// <summary>Where the server finds the quests its host offers.</summary>
public sealed class QuestOptions
{
    public const string Section = "Quests";

    /// <summary>
    /// The quest file, looked for from the server's folder up. Without one there are no quests.
    /// </summary>
    public string? File { get; set; }
}

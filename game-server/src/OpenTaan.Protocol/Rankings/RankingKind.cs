namespace OpenTaan.Protocol.Rankings;

/// <summary>One of the two rankings the client's ranking page has a tab for.</summary>
public enum RankingKind : uint
{
    Characters = 0,

    /// <summary>The teams of the league. The client has the tab only when its own server file enables the league.</summary>
    Teams = 1,
}

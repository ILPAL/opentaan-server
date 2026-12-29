namespace OpenTaan.Protocol.Rankings;

/// <summary>How a search of a ranking ended. The client ignores any other value.</summary>
public enum RankingSearchResult : byte
{
    /// <summary>Found, on the page the client was sent last.</summary>
    Found = 0,

    /// <summary>The client's message for a place nobody has.</summary>
    NoSuchPlace = 1,

    /// <summary>The client's message for a search that found nothing.</summary>
    NotFound = 2,
}

namespace OpenTaan.Protocol.Chat;

/// <summary>Why a chat line reached no one. The client has a message for each.</summary>
public enum ChatError : byte
{
    /// <summary>For a reason with no message of its own: the client says only that there was an error.</summary>
    Unknown = 0,

    /// <summary>No character of that name is online to be whispered to.</summary>
    NoSuchUser = 3,
}

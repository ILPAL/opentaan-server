namespace OpenTaan.Protocol.Chat;

/// <summary>Where a chat line goes, which decides how the client shows it.</summary>
public enum ChatType : byte
{
    /// <summary>To everyone in the speaker's channel lobby.</summary>
    Lobby = 1,

    /// <summary>To everyone in the speaker's room, while it waits, plays and shows its result.</summary>
    Room = 2,

    /// <summary>To the speaker's team. The client offers it only while a match is played.</summary>
    Team = 3,

    /// <summary>A whisper to a named character, and the copy its sender is shown, "To" the target.</summary>
    WhisperTo = 4,

    /// <summary>A whisper as the character it is sent to is shown it, "From" the sender.</summary>
    WhisperFrom = 5,
}

namespace OpenTaan.Protocol.Chat;

public enum ChatType : byte
{
    Lobby = 1,
    Room = 2,
    WhisperTo = 4,
    WhisperFrom = 5,
}

namespace OpenTaan.GameServer.Messenger;

/// <summary>What became of a messenger's login: linked to its game connection, or why not.</summary>
public enum MessengerBinding
{
    /// <summary>Linked to the game connection it names.</summary>
    Bound,

    /// <summary>The server has stopped offering the messenger.</summary>
    Closed,

    /// <summary>No live game connection of the login's account was offered the messenger.</summary>
    NoGameConnection,

    /// <summary>A messenger is already linked to that game connection.</summary>
    AlreadyAttached,

    /// <summary>The login names another character than the one that connection plays first.</summary>
    OtherCharacter,

    /// <summary>The login's private player id is not the one that connection was given.</summary>
    WrongPlayerId,

    /// <summary>The messenger came from another address than that connection.</summary>
    OtherAddress,
}

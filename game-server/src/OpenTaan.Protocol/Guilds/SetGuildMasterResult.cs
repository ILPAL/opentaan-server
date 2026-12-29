namespace OpenTaan.Protocol.Guilds;

/// <summary>The answer to <see cref="PqSetGuildMaster"/>. The client has a message for each.</summary>
public enum SetGuildMasterResult : uint
{
    HandedOver = 0,
    Failed = 1,
}

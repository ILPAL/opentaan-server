namespace OpenTaan.Protocol.Mail;

/// <summary>The stationery chosen by the sender.</summary>
public enum MailKind : byte
{
    System = 10,
    Normal = 11,
    Love = 12,
    Battle = 13,
}

/// <summary>The state shown for a letter in the inbox.</summary>
public enum MailState : byte
{
    Deleted = 0,
    Accepted = 1,
    Read = 2,
    Unread = 3,
}

/// <summary>The result shown by the compose dialog.</summary>
public enum SendMailResult : byte
{
    Sent = 0,
    RecipientNotFound = 1,
    Invalid = 2,
    Failed = 3,
    InsufficientGold = 4,
}

/// <summary>The result shown by the claim dialog.</summary>
public enum AcceptMailResult : uint
{
    Accepted = 0,
    Failed = 1,
    InventoryFull = 150,
    Expired = 151,
}

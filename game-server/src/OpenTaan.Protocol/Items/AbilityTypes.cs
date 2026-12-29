namespace OpenTaan.Protocol.Items;

/// <summary>What an <see cref="ItemOption.Type"/> changes, as the client numbers it. Only those the server acts on are named.</summary>
/// <remarks>
/// The client applies most of those below 100 itself: the shooter's from its own equipment,
/// and the others from the list its room's slot is sent. Two of them only lower the delay it
/// reports for a turn, which the server orders the turns by. The bonuses, such as a bracelet's,
/// are per cent of what a match pays, one type for the experience and one for the gold. The
/// client only shows their text: the server pays them.
/// </remarks>
public static class AbilityTypes
{
    /// <summary>More health, which a set of clothes gives. The client only shows the text: the server sends the health a match starts with.</summary>
    public const byte Health = 4;

    /// <summary>
    /// More of the special shot's gauge, which a set of clothes gives. The client only shows
    /// the text: the server sends how much of the gauge a character has.
    /// </summary>
    public const byte SpecialGauge = 5;

    /// <summary>More experience from every match.</summary>
    public const byte MatchExperience = 100;

    /// <summary>More gold from every match.</summary>
    public const byte MatchGold = 101;

    /// <summary>More experience from a match won.</summary>
    public const byte WinExperience = 102;

    /// <summary>More gold from a match won.</summary>
    public const byte WinGold = 103;

    /// <summary>More experience from a match lost.</summary>
    public const byte LossExperience = 104;

    /// <summary>More gold from a match lost.</summary>
    public const byte LossGold = 105;

    /// <summary>More experience for each medal the match awards.</summary>
    public const byte MedalExperience = 106;

    /// <summary>More gold for each medal the match awards.</summary>
    public const byte MedalGold = 107;

    /// <summary>More experience for each kill.</summary>
    public const byte KillExperience = 110;

    /// <summary>More gold for each kill.</summary>
    public const byte KillGold = 111;

    /// <summary>More experience for the captain of the team that wins.</summary>
    public const byte CaptainWinExperience = 112;

    /// <summary>More gold for the captain of the team that wins.</summary>
    public const byte CaptainWinGold = 113;

    /// <summary>More experience for a character alive at the match's end.</summary>
    public const byte SurvivalExperience = 114;

    /// <summary>More gold for a character alive at the match's end.</summary>
    public const byte SurvivalGold = 115;

    /// <summary>
    /// What a necklace gives its wearer: a fourth item slot in a match, and double the gold
    /// of its result card. The client shows half the gold it is sent for that card, with a
    /// badge, so the server sends and pays it doubled.
    /// </summary>
    public const byte Necklace = 200;

    /// <summary>
    /// What the better necklace gives beyond <see cref="Necklace"/>: a room its wearer hosts is
    /// a Super room. The client only shows the text, and the room as the server grades it.
    /// </summary>
    public const byte SuperRoom = 201;
}

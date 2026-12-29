namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// Tells which of the client's tables this server reads a file's records hold, so that a
/// file of another table is refused naming the table it holds.
/// </summary>
/// <remarks>
/// Each table is told by its first record, which is filed under a key of the table's width
/// and is an object of the table's first class. Records that hold nothing are read as any
/// of them.
/// </remarks>
internal static class ClientTables
{
    /// <summary>The table <paramref name="records"/> hold, as a refusal names it, or null when they hold none this server reads.</summary>
    public static string? NameOf(ReadOnlySpan<byte> records) =>
        ItemDropTable.Holds(records) ? ItemDropTable.Name
        : ShopTable.Holds(records) ? ShopTable.Name
        : ItemDefTable.Holds(records) ? ItemDefTable.Name
        : BingoCardTable.Holds(records) ? BingoCardTable.Name
        : OptionTable.Holds(records) ? OptionTable.Name
        : null;

    /// <summary>Why <paramref name="records"/>, which do not hold the table <paramref name="name"/>, are refused as it.</summary>
    public static string NotHeld(string name, ReadOnlySpan<byte> records) => NameOf(records) is { } other
        ? $"it holds {other}, not {name}"
        : $"it does not hold {name}, nor another table this server reads: its first record starts none of them";
}

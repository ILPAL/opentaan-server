using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The JSON of the client's shop table: the rows this server sells alone, under
/// <c>rows</c>, every field named as the row's member is, in camel case.
/// </summary>
/// <remarks>
/// It holds only what this server uses, so it does not convert back to the client's own
/// file. An item that never expires has no <c>days</c>, a row that sells no bingo card no
/// <c>bingoCardId</c>, one any character may buy no <c>minimumLevel</c>, and one that gives
/// no gold no <c>givenGold</c>. Reading refuses a member it does not expect, a missing one, and a row or an item that is null.
/// </remarks>
/// <seealso cref="ShopTable.TryGetListedRows"/>
public static class ShopTableJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        NewLine = "\n",
    };

    /// <summary>Reads the rows.</summary>
    /// <param name="json">The whole file.</param>
    /// <param name="rows">The rows, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> json, out IReadOnlyList<ShopRow> rows)
    {
        rows = [];
        try
        {
            var file = JsonSerializer.Deserialize<RowsFile>(ClientDataFile.WithoutByteOrderMark(json), Options)
                ?? throw new JsonException("The file holds null.");

            // The serializer holds a list's elements to no nullable annotation.
            if (file.Rows.Any(row => row is null))
            {
                throw new JsonException("A row is null.");
            }

            if (file.Rows.FirstOrDefault(row => row.Items.Any(item => item is null)) is { } withNull)
            {
                throw new JsonException($"An item of row {withNull.ShopItemId} is null.");
            }

            rows = file.Rows;
            return null;
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>The JSON of <paramref name="rows"/>.</summary>
    public static byte[] Write(IReadOnlyList<ShopRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return JsonSerializer.SerializeToUtf8Bytes(new RowsFile(rows), Options);
    }

    // The file: the rows under "rows".
    private sealed record RowsFile(IReadOnlyList<ShopRow> Rows);
}

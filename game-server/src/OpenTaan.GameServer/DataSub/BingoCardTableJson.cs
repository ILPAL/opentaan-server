using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTaan.Protocol.Bingo;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The JSON of the client's bingo card table: what this server uses of its cards alone,
/// under <c>cards</c>, every field named as the member is, in camel case.
/// </summary>
/// <remarks>
/// It holds only what this server uses, so it does not convert back to the client's own
/// file. A reward has <c>days</c> or <c>expires</c> only where the table gives it one.
/// Reading refuses a member it does not expect, a missing one, and a card, a cell or a
/// reward that is null.
/// </remarks>
/// <seealso cref="BingoCardTable.TryGetDefinitions"/>
public static class BingoCardTableJson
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
        Converters = { new JsonStringEnumConverter<BingoRewardKind>() },
    };

    /// <summary>Reads the cards.</summary>
    /// <param name="json">The whole file.</param>
    /// <param name="cards">The cards, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> json, out IReadOnlyList<BingoCardDefinition> cards)
    {
        cards = [];
        try
        {
            var file = JsonSerializer.Deserialize<CardsFile>(ClientDataFile.WithoutByteOrderMark(json), Options)
                ?? throw new JsonException("The file holds null.");

            // The serializer holds a list's elements to no nullable annotation.
            if (file.Cards.Any(card => card is null))
            {
                throw new JsonException("A card is null.");
            }

            if (file.Cards.FirstOrDefault(card => card.Cells.Any(cell => cell is null) || card.Rewards.Any(reward => reward is null)) is { } withNull)
            {
                throw new JsonException($"A cell or a reward of card {withNull.CardId} is null.");
            }

            cards = file.Cards;
            return null;
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>The JSON of <paramref name="cards"/>.</summary>
    public static byte[] Write(IReadOnlyList<BingoCardDefinition> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return JsonSerializer.SerializeToUtf8Bytes(new CardsFile(cards), Options);
    }

    // The file: the cards under "cards".
    private sealed record CardsFile(IReadOnlyList<BingoCardDefinition> Cards);
}

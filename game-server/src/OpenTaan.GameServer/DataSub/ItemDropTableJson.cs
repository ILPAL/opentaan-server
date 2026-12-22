using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The JSON of the client's item drop table: its rows alone, under <c>drops</c>, every field
/// named as the row's member is, in camel case.
/// </summary>
/// <remarks>
/// It holds only what this server uses, so it does not convert back to the client's own
/// file. Reading refuses a member it does not expect and a missing one.
/// </remarks>
public static class ItemDropTableJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        NewLine = "\n",
    };

    /// <summary>Reads the rows.</summary>
    /// <param name="json">The whole file.</param>
    /// <param name="drops">The rows, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> json, out IReadOnlyList<ItemDropRow> drops)
    {
        drops = [];
        try
        {
            var file = JsonSerializer.Deserialize<DropsFile>(ClientDataFile.WithoutByteOrderMark(json), Options)
                ?? throw new JsonException("The file holds null.");

            // The serializer holds a list's elements to no nullable annotation.
            if (file.Drops.Any(row => row is null))
            {
                throw new JsonException("A row is null.");
            }

            drops = file.Drops;
            return null;
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>The JSON of <paramref name="drops"/>.</summary>
    public static byte[] Write(IReadOnlyList<ItemDropRow> drops)
    {
        ArgumentNullException.ThrowIfNull(drops);
        return JsonSerializer.SerializeToUtf8Bytes(new DropsFile(drops), Options);
    }

    // The file: the rows under "drops".
    private sealed record DropsFile(IReadOnlyList<ItemDropRow> Drops);
}

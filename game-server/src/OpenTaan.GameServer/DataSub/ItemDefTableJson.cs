using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The JSON of the client's item table: what this server uses of each item alone, under
/// <c>items</c>, every field named as the item's member is, in camel case.
/// </summary>
/// <remarks>
/// It holds only what this server uses, so it does not convert back to the client's own
/// file. Reading refuses a member it does not expect, a missing one, and an item that is null.
/// </remarks>
/// <seealso cref="ItemDefTable.ToDefinitions"/>
public static class ItemDefTableJson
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

    /// <summary>Reads the items.</summary>
    /// <param name="json">The whole file.</param>
    /// <param name="items">The items, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> json, out IReadOnlyList<ItemDefinition> items)
    {
        items = [];
        try
        {
            var file = JsonSerializer.Deserialize<ItemsFile>(ClientDataFile.WithoutByteOrderMark(json), Options)
                ?? throw new JsonException("The file holds null.");

            // The serializer holds a list's elements to no nullable annotation.
            if (file.Items.Any(item => item is null))
            {
                throw new JsonException("An item is null.");
            }

            if (file.Items.Any(item => item.OptionGroups?.Any(group => group is null || group.Any(range => range is null)) == true))
            {
                throw new JsonException("An option group, or a range in one, is null.");
            }

            items = file.Items;
            return null;
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>The JSON of <paramref name="items"/>.</summary>
    public static byte[] Write(IReadOnlyList<ItemDefinition> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return JsonSerializer.SerializeToUtf8Bytes(new ItemsFile(items), Options);
    }

    // The file: the items under "items".
    private sealed record ItemsFile(IReadOnlyList<ItemDefinition> Items);
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The JSON of the client's item option table: what this server uses of it alone, its sets,
/// under <c>sets</c>, every field named as the member is, in camel case.
/// </summary>
/// <remarks>
/// It holds only what this server uses, so it does not convert back to the client's own
/// file. Reading refuses a member it does not expect, a missing one, and a set or a bonus
/// that is null.
/// </remarks>
/// <seealso cref="OptionTable.ToDefinitions"/>
public static class OptionTableJson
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

    /// <summary>Reads the sets.</summary>
    /// <param name="json">The whole file.</param>
    /// <param name="sets">The sets, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> json, out IReadOnlyList<OptionSetDefinition> sets)
    {
        sets = [];
        try
        {
            var file = JsonSerializer.Deserialize<SetsFile>(ClientDataFile.WithoutByteOrderMark(json), Options)
                ?? throw new JsonException("The file holds null.");

            // The serializer holds a list's elements to no nullable annotation.
            if (file.Sets.Any(set => set is null || set.Bonuses.Any(bonus => bonus is null)))
            {
                throw new JsonException("A set, or a bonus of one, is null.");
            }

            sets = file.Sets;
            return null;
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>The JSON of <paramref name="sets"/>, whose values must be numbers.</summary>
    public static byte[] Write(IReadOnlyList<OptionSetDefinition> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        return JsonSerializer.SerializeToUtf8Bytes(new SetsFile(sets), Options);
    }

    // The file: the sets under "sets".
    private sealed record SetsFile(IReadOnlyList<OptionSetDefinition> Sets);
}

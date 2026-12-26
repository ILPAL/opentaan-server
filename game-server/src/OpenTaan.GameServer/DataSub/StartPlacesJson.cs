using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The JSON of the places where characters start on the client's maps: each map with its
/// places, under <c>maps</c>, every field named as the record's member is, in camel case.
/// </summary>
/// <remarks>
/// The client keeps the places at the end of each of its map files, behind the map's
/// pictures, so this server reads them only from this extract of those files, never from
/// the files themselves. Reading refuses a member it does not expect and a missing one, but
/// for a place's <c>team</c>, left out where either may start, and its <c>group</c>, left
/// out for 0.
/// </remarks>
public static class StartPlacesJson
{
    /// <summary>What the file holds, as a line about it names it.</summary>
    public const string Name = "the places where characters start on the client's maps";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Reads the maps.</summary>
    /// <param name="json">The whole file.</param>
    /// <param name="maps">The maps, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> json, out IReadOnlyList<MapStartPlaces> maps)
    {
        maps = [];
        try
        {
            var file = JsonSerializer.Deserialize<MapsFile>(ClientDataFile.WithoutByteOrderMark(json), Options)
                ?? throw new JsonException("The file holds null.");

            // The serializer holds a list's elements to no nullable annotation.
            if (file.Maps.Any(map => map is null))
            {
                throw new JsonException("A map is null.");
            }

            if (file.Maps.FirstOrDefault(map => map.Places.Any(place => place is null)) is { } withNull)
            {
                throw new JsonException($"A place of map {withNull.MapId} is null.");
            }

            maps = file.Maps;
            return null;
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }
    }

    // The file: the maps under "maps".
    private sealed record MapsFile(IReadOnlyList<MapStartPlaces> Maps);
}

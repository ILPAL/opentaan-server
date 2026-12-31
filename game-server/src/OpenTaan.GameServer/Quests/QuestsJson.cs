using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using OpenTaan.GameServer.DataSub;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rooms;

namespace OpenTaan.GameServer.Quests;

/// <summary>Reads a host's list of quests, with each goal and reward named by its kind.</summary>
public static partial class QuestsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        AllowOutOfOrderMetadataProperties = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters =
        {
            new NamedValue<GameMode>(Enum.GetValues<GameMode>()),
            new NamedValue<QuestEmotion>(Enum.GetValues<QuestEmotion>()),
            new NamedValue<ItemBoxCatch>(Enum.GetValues<ItemBoxCatch>().Where(CatchItemBoxesGoal.Allows)),
        },
    };

    /// <summary>Reads the quests in order, leaving the checks on what they ask for to <see cref="QuestCatalog"/>.</summary>
    /// <param name="json">The whole file.</param>
    /// <param name="quests">The quests, or none when the file is refused.</param>
    /// <returns>Why the file is refused, or null when it is not.</returns>
    public static string? TryRead(ReadOnlySpan<byte> json, out IReadOnlyList<QuestDefinition> quests)
    {
        quests = [];
        json = ClientDataFile.WithoutByteOrderMark(json);
        try
        {
            // Optional fields may be left out. The serializer alone accepts explicit nulls
            // for those fields and for elements of every list.
            var reader = new Utf8JsonReader(json, new JsonReaderOptions
            {
                AllowTrailingCommas = Options.AllowTrailingCommas,
                CommentHandling = Options.ReadCommentHandling,
            });
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.Null)
                {
                    var line = json[..(int)reader.TokenStartIndex].Count((byte)'\n');
                    return At(line, null, "A value cannot be null. Leave out an optional field or give it a value.");
                }
            }

            // Reading a stream keeps errors on the field's line even when the serializer
            // waits for the end of the quest to set the field.
            using var stream = new MemoryStream(json.ToArray(), writable: false);
            quests = JsonSerializer.Deserialize<QuestsFile>(stream, Options)!.Quests;
            return null;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return Refusal(exception);
        }
    }

    // The serializer sometimes appends the position to the message. For a missing
    // kind that is the only place it gives the position.
    [GeneratedRegex(@" (?:Path: (?<path>\$.*?) \| )?LineNumber: (?<line>[0-9]+) \| BytePositionInLine: [0-9]+\.\z")]
    private static partial Regex Position();

    private static string Refusal(Exception exception)
    {
        var error = exception as JsonException;
        var line = error?.LineNumber;
        var path = error?.Path;
        var reason = exception.Message;
        var position = Position().Match(reason);
        if (position.Success)
        {
            line ??= long.Parse(position.Groups["line"].Value, CultureInfo.InvariantCulture);
            path ??= position.Groups["path"].Value;
            reason = reason[..position.Index];
        }

        if (exception is NotSupportedException)
        {
            reason = "Each goal and reward needs a 'kind'.";
        }

        return line is { } number ? At(number, path, reason) : reason;
    }

    private static string At(long line, string? path, string reason) =>
        string.IsNullOrEmpty(path) ? $"Line {line + 1}: {reason}" : $"Line {line + 1} ({path}): {reason}";

    private sealed record QuestsFile(IReadOnlyList<QuestDefinition> Quests);

    // A single name in camel case. The usual enum converter also accepts several names joined by commas.
    private sealed class NamedValue<T>(IEnumerable<T> values) : JsonConverter<T>
        where T : struct, Enum
    {
        private readonly Dictionary<string, T> _names = values.ToDictionary(Name, StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && _names.TryGetValue(reader.GetString()!, out var value)
                ? value
                : throw new JsonException($"Expected one of {string.Join(", ", _names.Keys)}.");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(Name(value));

        private static string Name(T value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
    }
}

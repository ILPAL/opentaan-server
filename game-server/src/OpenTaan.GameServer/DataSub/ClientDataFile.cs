namespace OpenTaan.GameServer.DataSub;

/// <summary>The forms a file of the client's data can take, each told apart by its first bytes.</summary>
public enum ClientDataFormat
{
    /// <summary>The client's own file. See <see cref="OriginalFile"/>.</summary>
    Original,

    /// <summary>XML of every field of the client's records, which converts back to the client's own file.</summary>
    Xml,

    /// <summary>JSON of only what this server uses of the client's records.</summary>
    Json,
}

/// <summary>Reads a file of the client's data and tells which <see cref="ClientDataFormat"/> it is in.</summary>
/// <remarks>
/// The form is told from the content, never from the file's name: a host names the file
/// in a setting, and the same table can come in any of the forms.
/// </remarks>
public static class ClientDataFile
{
    /// <summary>The most bytes a file may have, and the most its records may have once taken out of the client's own file.</summary>
    public const int MaximumSize = 16 << 20;

    /// <summary>The refusal of a file in none of the forms.</summary>
    internal const string InNoFormat = "it is not the client's own file, nor XML, nor JSON";

    /// <summary>The form of <paramref name="file"/>, or null when it is in none of them.</summary>
    /// <remarks>
    /// The client's own file starts with the size of the rest of it; XML and JSON with
    /// <c>&lt;</c> and <c>{</c>, after any byte order mark and white space. The XML the client
    /// itself comes with is in UTF-16, after its byte order mark.
    /// </remarks>
    public static ClientDataFormat? FormatOf(ReadOnlySpan<byte> file)
    {
        if (OriginalFile.Holds(file))
        {
            return ClientDataFormat.Original;
        }

        if (file is [0xFF, 0xFE, (byte)'<', 0, ..])
        {
            return ClientDataFormat.Xml;
        }

        var text = WithoutByteOrderMark(file);
        var start = text.IndexOfAnyExcept(" \t\r\n"u8);
        return start < 0 ? null : text[start] switch
        {
            (byte)'<' => ClientDataFormat.Xml,
            (byte)'{' => ClientDataFormat.Json,
            _ => null,
        };
    }

    /// <summary>Reads the whole of <paramref name="path"/>, refusing a file larger than <see cref="MaximumSize"/>.</summary>
    /// <param name="path">The file.</param>
    /// <param name="file">Its bytes, or empty when it cannot be read.</param>
    /// <returns>Why the file cannot be read, or null when it was.</returns>
    public static string? TryRead(string path, out byte[] file)
    {
        file = [];
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > MaximumSize)
            {
                return $"it is larger than {MaximumSize} bytes";
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            file = bytes;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
    }

    /// <summary><paramref name="text"/> without the UTF-8 byte order mark it may start with.</summary>
    internal static ReadOnlySpan<byte> WithoutByteOrderMark(ReadOnlySpan<byte> text) =>
        text is [0xEF, 0xBB, 0xBF, ..] ? text[3..] : text;
}

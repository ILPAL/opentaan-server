using OpenTaan.Protocol.Data;

namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// The commands a host runs on files of the client's data in place of starting the server:
/// <c>identify</c> says which table and which form each file holds, and <c>convert</c> writes
/// the table a file holds in another form.
/// </summary>
/// <remarks>
/// <para>
/// They read the files as the server does, by their content and whatever they are called,
/// and need neither a database nor settings. A file or a folder a command names, and the
/// folder of a file it writes, is found by the function it is given, as the server finds a
/// file a setting names. The client's own file and its XML convert to
/// each other and keep every record; either converts to the JSON of what the server uses,
/// which holds nothing else, so it converts to no other form. Before a conversion writes its
/// output, it reads what it would write back, and refuses unless it gives the same records,
/// or the same JSON.
/// </para>
/// <para>
/// A conversion never writes over a file that is there already. A command that did what it
/// was asked ends with <see cref="Done"/>; one that refused a file, or found no file where
/// it was told one was, with <see cref="Refused"/>; one not given as <see cref="Usage"/> says,
/// with <see cref="Misused"/>.
/// </para>
/// </remarks>
public static class ClientDataCommand
{
    /// <summary>The name of the command that says what each file holds.</summary>
    public const string IdentifyName = "identify";

    /// <summary>The name of the command that writes a file's table in another form.</summary>
    public const string ConvertName = "convert";

    /// <summary>How the commands are given.</summary>
    public const string Usage = """
        Usage:
          identify <file or folder>...
          convert <input> <output> --to original|xml|json
        """;

    /// <summary>The exit code of a command that did what it was asked.</summary>
    public const int Done = 0;

    /// <summary>The exit code of a command that refused a file, or found none where it was told one was.</summary>
    public const int Refused = 1;

    /// <summary>The exit code of a command not given as <see cref="Usage"/> says.</summary>
    public const int Misused = 2;

    private const string ToOption = "--to";

    private static readonly TableForms[] Tables =
    [
        new TableForms<ItemDropTable>(
            ItemDropTable.Name,
            nameof(ItemDropTable),
            ItemDropTable.TryRead,
            table => table.ToRecords(),
            ItemDropTableXml.TryRead,
            ItemDropTableXml.Write,
            (ItemDropTable table, out byte[] json) =>
            {
                json = ItemDropTableJson.Write(table.Drops);
                return null;
            },
            (ReadOnlySpan<byte> json) => ItemDropTableJson.TryRead(json, out _)),
        new TableForms<ShopTable>(
            ShopTable.Name,
            nameof(ShopTable),
            ShopTable.TryRead,
            table => table.ToRecords(),
            ShopTableXml.TryRead,
            ShopTableXml.Write,
            (ShopTable table, out byte[] json) =>
            {
                var problem = table.TryGetListedRows(out var rows);
                json = problem is null ? ShopTableJson.Write(rows) : [];
                return problem;
            },
            (ReadOnlySpan<byte> json) => ShopTableJson.TryRead(json, out _)),
        new TableForms<ItemDefTable>(
            ItemDefTable.Name,
            nameof(ItemDefTable),
            ItemDefTable.TryRead,
            table => table.ToRecords(),
            ItemDefTableXml.TryRead,
            ItemDefTableXml.Write,
            (ItemDefTable table, out byte[] json) =>
            {
                var items = table.ToDefinitions();
                var problem = items.Select(item => item.AbilityProblem).FirstOrDefault(problem => problem is not null);
                json = problem is null ? ItemDefTableJson.Write(items) : [];
                return problem;
            },
            (ReadOnlySpan<byte> json) => ItemDefTableJson.TryRead(json, out _)),
        new TableForms<BingoCardTable>(
            BingoCardTable.Name,
            nameof(BingoCardTable),
            BingoCardTable.TryRead,
            table => table.ToRecords(),
            BingoCardTableXml.TryRead,
            BingoCardTableXml.Write,
            (BingoCardTable table, out byte[] json) =>
            {
                var problem = table.TryGetDefinitions(out var cards);
                json = problem is null ? BingoCardTableJson.Write(cards) : [];
                return problem;
            },
            (ReadOnlySpan<byte> json) => BingoCardTableJson.TryRead(json, out _)),
        new TableForms<OptionTable>(
            OptionTable.Name,
            nameof(OptionTable),
            OptionTable.TryRead,
            table => table.ToRecords(),
            OptionTableXml.TryRead,
            OptionTableXml.Write,
            (OptionTable table, out byte[] json) =>
            {
                var sets = table.ToDefinitions();
                var problem = sets.Select(set => set.ValueProblem).FirstOrDefault(problem => problem is not null);
                json = problem is null ? OptionTableJson.Write(sets) : [];
                return problem;
            },
            (ReadOnlySpan<byte> json) => OptionTableJson.TryRead(json, out _)),
    ];

    private delegate string? RecordsReader<T>(ReadOnlySpan<byte> records, out T table);

    private delegate string? XmlFormReader<T>(ReadOnlySpan<byte> xml, out T table, out EnvelopeWrapping wrapping);

    private delegate string? JsonFormWriter<T>(T table, out byte[] json);

    private delegate string? JsonFormReader(ReadOnlySpan<byte> json);

    /// <summary>Whether <paramref name="args"/> name one of the commands: whether the first is one of their names.</summary>
    public static bool Names(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args is [IdentifyName or ConvertName, ..];
    }

    /// <summary>Runs the command <paramref name="args"/> name.</summary>
    /// <param name="args">The command's name, then what it is given.</param>
    /// <param name="output">Where it says what it found or wrote.</param>
    /// <param name="error">Where it says why it refused, and how the commands are given.</param>
    /// <param name="locate">The full path of the file or the folder a path names, or null when there is neither.</param>
    /// <returns><see cref="Done"/>, <see cref="Refused"/> or <see cref="Misused"/>.</returns>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error, Func<string, string?> locate)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(locate);
        return args switch
        {
            [IdentifyName, _, ..] => Identify(args.Skip(1), output, error, locate),
            [ConvertName, ..] when TryReadConvert(args, out var input, out var written, out var form) => Convert(input, written, form, output, error, locate),
            _ => Misuse(error),
        };
    }

    private static int Identify(IEnumerable<string> paths, TextWriter output, TextWriter error, Func<string, string?> locate)
    {
        var code = Done;
        foreach (var path in paths)
        {
            var found = locate(path);
            if (found is not null && Directory.Exists(found))
            {
                foreach (var file in Directory.EnumerateFiles(found).Order(StringComparer.Ordinal))
                {
                    output.WriteLine($"{file}: {Describe(file)}");
                }
            }
            else if (found is not null)
            {
                output.WriteLine($"{found}: {Describe(found)}");
            }
            else
            {
                error.WriteLine($"{path}: there is no such file or folder");
                code = Refused;
            }
        }

        return code;

        static string Describe(string file) =>
            ClientDataFile.TryRead(file, out var bytes) is { } unreadable ? $"it cannot be read: {unreadable}" : Read(bytes).Description;
    }

    private static int Convert(string input, string written, ClientDataFormat form, TextWriter output, TextWriter error, Func<string, string?> locate)
    {
        var from = locate(input);
        var target = written;
        if (Problem(out var description) is { } problem)
        {
            error.WriteLine($"{input} is not converted: {problem}");
            return Refused;
        }

        output.WriteLine($"{target}: {description}, from {from}");
        return Done;

        string? Problem(out string description)
        {
            description = string.Empty;
            if (from is null || !File.Exists(from))
            {
                return "there is no such file";
            }

            var folder = Path.GetDirectoryName(written);
            var name = Path.GetFileName(written);
            if (name.Length == 0)
            {
                return $"{written} names no file to write it to";
            }

            if (locate(string.IsNullOrEmpty(folder) ? "." : folder) is not { } into || !Directory.Exists(into))
            {
                return $"there is no folder {folder} to write it in";
            }

            target = Path.GetFullPath(Path.Combine(into, name));
            if (Path.GetFullPath(from) == Path.GetFullPath(target))
            {
                return "the output is the file itself";
            }

            if (File.Exists(target) || Directory.Exists(target))
            {
                return $"{target} is there already, and a conversion never writes over a file";
            }

            if (ClientDataFile.TryRead(from, out var bytes) is { } unreadable)
            {
                return $"it cannot be read: {unreadable}";
            }

            var reading = Read(bytes);
            return reading.Loaded is not { } loaded ? reading.Description
                : loaded.TryWrite(form, out var converted, out description) ?? Write(target, converted);
        }

        static string? Write(string path, byte[] file)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                stream.Write(file);
                return null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return $"its output cannot be written: {exception.Message}";
            }
        }
    }

    private static bool TryReadConvert(IReadOnlyList<string> args, out string input, out string written, out ClientDataFormat form)
    {
        (input, written, form) = (string.Empty, string.Empty, default);
        var paths = new List<string>();
        ClientDataFormat? to = null;
        for (var index = 1; index < args.Count; index++)
        {
            if (args[index] != ToOption)
            {
                paths.Add(args[index]);
            }
            else if (to is not null || index + 1 == args.Count || FormNamed(args[++index]) is not { } named)
            {
                return false;
            }
            else
            {
                to = named;
            }
        }

        if (paths is not [var from, var into] || to is not { } chosen || from.StartsWith('-') || into.StartsWith('-'))
        {
            return false;
        }

        (input, written, form) = (from, into, chosen);
        return true;
    }

    private static ClientDataFormat? FormNamed(string name) => name.ToUpperInvariant() switch
    {
        "ORIGINAL" => ClientDataFormat.Original,
        "XML" => ClientDataFormat.Xml,
        "JSON" => ClientDataFormat.Json,
        _ => null,
    };

    private static int Misuse(TextWriter error)
    {
        error.WriteLine(Usage);
        return Misused;
    }

    // What a file holds: how a line of identify says it, and, when it holds a table this
    // server reads in a form it can convert, the table read.
    private static Reading Read(ReadOnlySpan<byte> file)
    {
        switch (ClientDataFile.FormatOf(file))
        {
            case ClientDataFormat.Original:
                if (OriginalFile.TryRead(file, out var records, out var wrapping) is { } damaged)
                {
                    return new Reading($"{FormName(ClientDataFormat.Original)}, refused: {damaged}", null);
                }

                var held = ClientTables.NameOf(records);
                return Tables.FirstOrDefault(table => table.Name == held) is { } own ? own.ReadOwn(records, wrapping)
                    : new Reading($"{FormName(ClientDataFormat.Original)} of no table this server reads", null);
            case ClientDataFormat.Xml:
                if (ClientDataXml.TryReadRootName(file, out var root) is { } malformed)
                {
                    return new Reading($"{FormName(ClientDataFormat.Xml)}, refused: {malformed}", null);
                }

                if (root == MissionXml.RootName)
                {
                    return MissionXml.TryRead(file, out var mission) is { } unusable
                        ? new Reading($"{FormName(ClientDataFormat.Xml)}, refused: {unusable}", null)
                        : new Reading($"{FormName(ClientDataFormat.Xml)} of a mission of {mission!.Levels.Count} {(mission.Levels.Count == 1 ? "level" : "levels")}, the client's own file of it", new MissionFile());
                }

                return Tables.FirstOrDefault(table => table.XmlRoot == root) is { } xml ? xml.ReadXml(file)
                    : new Reading($"{FormName(ClientDataFormat.Xml)} of no table this server reads: its root is {root}", null);
            case ClientDataFormat.Json:
                foreach (var table in Tables)
                {
                    if (table.ReadsJson(file))
                    {
                        return new Reading(table.Describe(ClientDataFormat.Json), new JsonFile());
                    }
                }

                return StartPlacesJson.TryRead(file, out _) is null
                    ? new Reading($"{FormName(ClientDataFormat.Json)} of {StartPlacesJson.Name}", new JsonFile())
                    : new Reading($"{FormName(ClientDataFormat.Json)} of no table this server reads", null);
            default:
                return new Reading(ClientDataFile.InNoFormat, null);
        }
    }

    private static string FormName(ClientDataFormat form) => form switch
    {
        ClientDataFormat.Original => "the client's own file",
        ClientDataFormat.Xml => "XML",
        _ => "JSON",
    };

    // What a file holds, as a line of identify says it, and the table it holds, read, or
    // null when there is none to convert.
    private sealed record Reading(string Description, ILoaded? Loaded);

    // A table read from a file, which writes itself in another form.
    private interface ILoaded
    {
        string? TryWrite(ClientDataFormat form, out byte[] file, out string description);
    }

    // A file of JSON, which holds only what the server uses.
    private sealed class JsonFile : ILoaded
    {
        public string? TryWrite(ClientDataFormat form, out byte[] file, out string description)
        {
            (file, description) = ([], string.Empty);
            return form == ClientDataFormat.Json ? "it is JSON already"
                : "it is JSON, which holds only what the server uses, so it converts to no other form";
        }
    }

    // The client's own file of a mission, which is XML and has no other form.
    private sealed class MissionFile : ILoaded
    {
        public string? TryWrite(ClientDataFormat form, out byte[] file, out string description)
        {
            (file, description) = ([], string.Empty);
            return "it is a mission, which the server reads as it is and converts to no other form";
        }
    }

    // How one of the tables is read and written in each form.
    private abstract class TableForms
    {
        public abstract string Name { get; }

        public abstract string XmlRoot { get; }

        public abstract Reading ReadOwn(byte[] records, EnvelopeWrapping wrapping);

        public abstract Reading ReadXml(ReadOnlySpan<byte> xml);

        public abstract bool ReadsJson(ReadOnlySpan<byte> json);

        public string Describe(ClientDataFormat form) => form == ClientDataFormat.Json
            ? $"{FormName(form)} of what the server uses of {Name}"
            : $"{FormName(form)} of {Name}";
    }

    private sealed class TableForms<T>(
        string name,
        string xmlRoot,
        RecordsReader<T> fromRecords,
        Func<T, byte[]> toRecords,
        XmlFormReader<T> fromXml,
        Func<T, EnvelopeWrapping, byte[]> toXml,
        JsonFormWriter<T> toJson,
        JsonFormReader readsJson) : TableForms
    {
        public override string Name => name;

        public override string XmlRoot => xmlRoot;

        public override Reading ReadOwn(byte[] records, EnvelopeWrapping wrapping) =>
            fromRecords(records, out var table) is { } problem
                ? new Reading($"{FormName(ClientDataFormat.Original)}, refused: {problem}", null)
                : new Reading(Describe(ClientDataFormat.Original), new Loaded(this, ClientDataFormat.Original, table, wrapping));

        public override Reading ReadXml(ReadOnlySpan<byte> xml) =>
            fromXml(xml, out var table, out var wrapping) is { } problem
                ? new Reading($"{FormName(ClientDataFormat.Xml)}, refused: {problem}", null)
                : new Reading(Describe(ClientDataFormat.Xml), new Loaded(this, ClientDataFormat.Xml, table, wrapping));

        public override bool ReadsJson(ReadOnlySpan<byte> json) => readsJson(json) is null;

        // The table in `form`, once what it writes reads back the same.
        private string? TryWrite(T table, EnvelopeWrapping wrapping, ClientDataFormat form, out byte[] file)
        {
            var records = toRecords(table);
            switch (form)
            {
                case ClientDataFormat.Original:
                    file = OriginalFile.Write(records, wrapping);
                    return OriginalFile.TryRead(file, out var back, out _) is null && fromRecords(back, out var again) is null
                        && toRecords(again).AsSpan().SequenceEqual(records)
                        ? null
                        : "its records would not read back the same";
                case ClientDataFormat.Xml:
                    try
                    {
                        file = toXml(table, wrapping);
                    }
                    catch (ArgumentException exception)
                    {
                        file = [];
                        return exception.Message;
                    }

                    return fromXml(file, out var fromFile, out _) is null && toRecords(fromFile).AsSpan().SequenceEqual(records)
                        ? null
                        : "its XML would not read back to the same records";
                default:
                    var problem = toJson(table, out file);
                    return problem ?? (readsJson(file) is null ? null : "its JSON would not read back");
            }
        }

        private sealed class Loaded(TableForms<T> forms, ClientDataFormat form, T table, EnvelopeWrapping wrapping) : ILoaded
        {
            public string? TryWrite(ClientDataFormat to, out byte[] file, out string description)
            {
                description = forms.Describe(to);
                if (to == form)
                {
                    file = [];
                    return $"it is {FormName(to)} already";
                }

                return forms.TryWrite(table, wrapping, to, out file);
            }
        }
    }
}
